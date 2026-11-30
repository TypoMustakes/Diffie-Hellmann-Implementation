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

	private Channel<byte[]> _incomingMessages = Channel.CreateUnbounded<byte[]>();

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

		peerToPeerService.DataReceived += data =>
		{
			_incomingMessages.Writer.TryWrite(data);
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

		Log?.Invoke("Sending public key...");
		await peerToPeerService.SendAsync(publicKeyBytes);
		Log?.Invoke("Public key sent. Waiting for peer's public key...");
		byte[] remotePublicKeyBytes = await _incomingMessages.Reader.ReadAsync();
		Log?.Invoke("Remote public key received");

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

	public async Task<byte[]> DecryptNext()
	{
		return cryptoService.Decrypt(await _incomingMessages.Reader.ReadAsync());
	}
}
