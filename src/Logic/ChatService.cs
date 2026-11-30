using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Numerics;
using System.Text;
using System.Threading.Channels;
using Network;

namespace Logic;

public class ChatService : IChatService
{
	private IHkdf hkdfService;
	private ICrypto cryptoService;
	private IDhKeyExchange dhKeyExchangeService;
	private IPeerToPeerService peerToPeerService;

	private const int fileChunkSize = 64 * 1024;
	private const long maxFileSize = 1024L * 1024 * 1024;
	private string receivedFilesDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Personal);
	public string IncomingFilesDirectory
	{
		get => receivedFilesDirectory;
		set
		{
			receivedFilesDirectory = Path.Combine(
				Environment.GetFolderPath(
					Environment.SpecialFolder.UserProfile
				),
				value
			);
		}
	}

	private readonly ConcurrentDictionary<Guid, ReceiveFileState> activeTransfers = new();
	
	public event Action<string> FileReceived;
	public event Action<string> Log;
	public event Action<string> NewTextMessage;

	private Channel<byte[]> _handshakeMessageChannel = Channel.CreateUnbounded<byte[]>();

	public ChatService(
		IHkdf hkdfService,
		ICrypto cryptoService,
		IDhKeyExchange dhKeyExchangeService,
		IPeerToPeerService peerToPeerService
	)
	{
		this.hkdfService = hkdfService;
		this.cryptoService = cryptoService;
		this.dhKeyExchangeService = dhKeyExchangeService;
		this.peerToPeerService = peerToPeerService;

		peerToPeerService.DataReceived += async (data) =>
		{
			if (data == null || data.Length == 0)
				return;
			
			try
			{
				switch ((MessageType)data[0])
				{
					case MessageType.Handshake:
						_handshakeMessageChannel.Writer.TryWrite(data);
						break;
						
					case MessageType.Text:
						NewTextMessage?.Invoke(
							Encoding.UTF8.GetString(
								await DecryptTextMessage(data)
							)
						);
						break;
						
					case MessageType.FileStart:
						await HandleFileStartAsync(data);
						break;
						
					case MessageType.FileChunk:
						await HandleFileChunkAsync(data);
						break;
						
					case MessageType.FileEnd:
						await HandleFileEndAsync(data);
						break;
				}
			}
			catch (Exception ex)
			{
				Log?.Invoke($"RECEIVE ERROR: {ex}");
			}
		};
		
		peerToPeerService.PeerLost += async () =>
		{
			Log?.Invoke("Peer lost. Attempting to reconnect...");
			await InitializeAsync();
		};
	}

	public async Task InitializeAsync()
	{
		Log?.Invoke("Waiting for a peer...");
		await peerToPeerService.WaitForPeer();
		Log?.Invoke($"Peer found: {peerToPeerService.PeerAddress}");
		cryptoService.Key = await PerformKeyExchange();
	}

	private async Task<byte[]> PerformKeyExchange()
	{
		BigInteger privateKey = dhKeyExchangeService.GeneratePrivateKey();
		BigInteger publicKey = dhKeyExchangeService.GeneratePublicKey(privateKey);
		byte[] publicKeyBytes =	publicKey.ToByteArray(
			isUnsigned: true,
			isBigEndian: true
		);

		byte[] packet = new byte[1 + publicKeyBytes.Length];
		packet[0] = (byte)MessageType.Handshake;
		Buffer.BlockCopy(
			publicKeyBytes, 0,
			packet, 1,
			publicKeyBytes.Length
		);

		Log?.Invoke("Sending public key...");
		await peerToPeerService.SendAsync(packet);
		Log?.Invoke("Public key sent. Waiting for peer's public key...");
		byte[] received = await _handshakeMessageChannel.Reader.ReadAsync();
		Log?.Invoke("Remote public key received");

		if (received.Length < 2 || received[0] != (byte)MessageType.Handshake)
		{
			throw new InvalidOperationException(
				"Expected handshake packet."
			);
		}

		byte[] remotePublicKeyBytes = received[1..];

		BigInteger remotePublicKey = new BigInteger(
			remotePublicKeyBytes,
			isUnsigned: true,
			isBigEndian: true
		);

		BigInteger sharedSecret = dhKeyExchangeService.DeriveSharedSecret(
			privateKey,
			remotePublicKey
		);

		// Derive AES key.
		byte[] aesKey = hkdfService.DeriveKey(sharedSecret);

		Log?.Invoke($"Derived shared AES key: {Convert.ToHexString(aesKey)}");
		Log?.Invoke($"AES key length: {aesKey.Length} bytes");

		return aesKey;
	}
	
	public async Task SendTextMessage(string clearText)
	{
		EncryptedData data = cryptoService.Encrypt(
			MessageType.Text,
			Encoding.UTF8.GetBytes(clearText)
		);
		
		// Package IV + ciphertext.
		byte[] packet = data.ToPacket();
		
		Log?.Invoke($"Sending {clearText}...");
		await peerToPeerService.SendAsync(packet);
		Log?.Invoke("Message sent");
	}

	private async Task<byte[]> DecryptTextMessage(byte[] message)
	{
		return cryptoService.Decrypt(message);
	}

	public async Task SendFileAsync(string filePath)
	{
		if (!File.Exists(filePath))
		{
			throw new FileNotFoundException(
				"File does not exist.", filePath
			);
		}
		
		FileInfo fileInfo = new FileInfo(filePath);
		
		if (fileInfo.Length > maxFileSize)
		{
			throw new InvalidOperationException(
				"File exceeds the maximum allowed size."
			);
		}
		
		Guid transferId = Guid.NewGuid();
		
		string fileName = Path.GetFileName(filePath);
		byte[] fileNameBytes = Encoding.UTF8.GetBytes(fileName);
		
		if (fileNameBytes.Length > ushort.MaxValue)
		{
			throw new InvalidOperationException("Filename is too long.");
		}
		
		Log?.Invoke($"Starting file transfer: {fileName}");
		
		byte[] startPayload = new byte[
			16 + 8 + 2 + fileNameBytes.Length
		];
		
		transferId.TryWriteBytes(startPayload.AsSpan(0, 16));
		
		BinaryPrimitives.WriteInt64BigEndian(
			startPayload.AsSpan(16, 8),
			fileInfo.Length
		);
		
		BinaryPrimitives.WriteUInt16BigEndian(
			startPayload.AsSpan(24, 2),
			(ushort)fileNameBytes.Length
		);
		
		Buffer.BlockCopy(
			fileNameBytes, 0,
			startPayload, 26,
			fileNameBytes.Length
		);
		
		await SendEncryptedPacket(
			MessageType.FileStart,
			startPayload
		);
		
		byte[] buffer = new byte[fileChunkSize];
		
		long offset = 0;
		
		using (FileStream stream = new FileStream(
				   filePath,
				   FileMode.Open,
				   FileAccess.Read,
				   FileShare.Read,
				   fileChunkSize,
				   useAsync: true
			   ))
			  {
				  int bytesRead;
				  
				  while ((bytesRead = await stream.ReadAsync(buffer)) > 0)
				  {
					  byte[] chunkPayload = new byte[24 + bytesRead];
					  
					  transferId.TryWriteBytes(
						  chunkPayload.AsSpan(0, 16)
					  );
					  
					  BinaryPrimitives.WriteInt64BigEndian(
						  chunkPayload.AsSpan(16, 8),
						  offset
					  );
					  
					  Buffer.BlockCopy(
						  buffer, 0,
						  chunkPayload, 24,
						  bytesRead
					  );
					  
					  await SendEncryptedPacket(
						  MessageType.FileChunk,
						  chunkPayload
					  );
					  
					  offset += bytesRead;
				  }
			  }
		
		byte[] endPayload = transferId.ToByteArray();
		
		await SendEncryptedPacket(
			MessageType.FileEnd,
			endPayload
		);
		
		Log?.Invoke($"File sent: {fileName}");
	}

	private async Task SendEncryptedPacket(MessageType type, byte[] payload)
	{
		EncryptedData encrypted = cryptoService.Encrypt(
			type,
			payload
		);
		
		await peerToPeerService.SendAsync(
			encrypted.ToPacket()
		);
	}
	
	private async Task HandleFileStartAsync(byte[] packet)
	{
		Log?.Invoke("Handling file start");
		byte[] payload = cryptoService.Decrypt(packet);
		
		if (payload.Length < 26)
			throw new InvalidOperationException(
				"Invalid FileStart packet."
			);
		
		Guid transferId = new Guid(payload.AsSpan(0, 16));
		
		long fileSize = BinaryPrimitives.ReadInt64BigEndian(
			payload.AsSpan(16, 8)
		);
		
		ushort nameLength = BinaryPrimitives.ReadUInt16BigEndian(
			payload.AsSpan(24, 2)
		);
		
		if (fileSize < 0 || fileSize > maxFileSize)
			throw new InvalidOperationException(
				"Invalid file size."
			);
		
		if (payload.Length != 26 + nameLength)
			throw new InvalidOperationException(
				"Invalid filename length."
			);

		string fileName = Encoding.UTF8.GetString(
			payload, 26, nameLength
		);
		
		// Prevent directory traversal through filenames.
		
		fileName = Path.GetFileName(fileName);
		
		if (string.IsNullOrWhiteSpace(fileName))
			throw new InvalidOperationException(
				"Invalid filename."
			);
		
		Directory.CreateDirectory(receivedFilesDirectory);
		
		string finalPath = Path.Combine(
			receivedFilesDirectory,
			$"{transferId:N}_{fileName}"
		);
		
		string temporaryPath = finalPath + ".part";
		
		FileStream stream = new FileStream(
			temporaryPath,
			FileMode.CreateNew,
			FileAccess.Write,
			FileShare.None,
			fileChunkSize,
			useAsync: true
		);
		
		ReceiveFileState state = new ReceiveFileState
		{
			FileName = fileName,
			ExpectedSize = fileSize,
			ReceivedSize = 0,
			TemporaryPath = temporaryPath,
			FinalPath = finalPath,
			Stream = stream
		};
		
		if (!activeTransfers.TryAdd(transferId, state))
		{
			await stream.DisposeAsync();
			File.Delete(temporaryPath);
			
			throw new InvalidOperationException(
				"Duplicate transfer ID."
			);
		}
		
		Log?.Invoke(
			$"Receiving file: {fileName} ({fileSize} bytes)"
		);
	}
	
	private async Task HandleFileChunkAsync(byte[] packet)
	{
		Log?.Invoke("1. Entered chunk handler");
		byte[] payload = cryptoService.Decrypt(packet);

		Log?.Invoke($"2. Chunk decrypted. Got {payload.Length} bytes");

		if (payload.Length < 24)
			throw new InvalidOperationException(
				"Invalid FileChunk packet."
			);

		Log?.Invoke("3. Payload length validated");
		
		Guid transferId = new Guid(payload.AsSpan(0, 16));
		
		long offset = BinaryPrimitives.ReadInt64BigEndian(
			payload.AsSpan(16, 8)
		);
		
		if (!activeTransfers.TryGetValue(
				transferId, out ReceiveFileState state
			))
		{
			throw new InvalidOperationException(
				"Unknown file transfer."
			);
		}
		
		int chunkLength = payload.Length - 24;
		
		// Ensure chunks arrive in the expected order.
		
		if (offset != state.ReceivedSize)
			throw new InvalidOperationException(
				"Unexpected file chunk offset."
			);
		
		if (chunkLength == 0 ||
			state.ReceivedSize + chunkLength > state.ExpectedSize)
		{
			throw new InvalidOperationException(
				"Invalid file chunk size."
			);
		}
		
		await state.Stream.WriteAsync(
			payload.AsMemory(24, chunkLength)
		);
		
		state.ReceivedSize += chunkLength;
	}

	private async Task HandleFileEndAsync(byte[] packet)
	{
		Log?.Invoke("Handling file end");
		byte[] payload = cryptoService.Decrypt(packet);
		
		if (payload.Length != 16)
			throw new InvalidOperationException(
				"Invalid FileEnd packet."
			);
		
		Guid transferId = new Guid(payload);
		
		if (!activeTransfers.TryRemove(
				transferId, out ReceiveFileState state
			))
		{
			throw new InvalidOperationException(
				"Unknown file transfer."
		);
	}

	await state.Stream.FlushAsync();
	await state.Stream.DisposeAsync();

	// Verify that the complete file was received.

	if (state.ReceivedSize != state.ExpectedSize)
	{
		File.Delete(state.TemporaryPath);

		throw new InvalidOperationException(
			"File transfer incomplete."
		);
	}

	File.Move(
		state.TemporaryPath,
		state.FinalPath
	);

	FileReceived?.Invoke(state.FinalPath);
}
	
	private class ReceiveFileState
	{
		public string FileName { get; init; }
		public string TemporaryPath { get; init; }
		public string FinalPath { get; init; }
		
		public long ExpectedSize { get; init; }
		public long ReceivedSize { get; set; }
		
		public FileStream Stream { get; init; }
	}
}
