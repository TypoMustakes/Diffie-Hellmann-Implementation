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
			switch (data[0])
			{
				case (byte)MessageType.Handshake:
					_handshakeMessageChannel.Writer.TryWrite(data);
					break;
				case (byte)MessageType.Text:
					NewTextMessage?.Invoke(
						Encoding.UTF8.GetString(
							await DecryptTextMessage(data)
						)
					);
					break;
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

	public async Task<byte[]> DecryptTextMessage(byte[] message)
	{
		return cryptoService.Decrypt(message);
	}
}
