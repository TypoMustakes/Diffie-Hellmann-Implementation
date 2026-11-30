using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Channels;
using Logic;
using Microsoft.Extensions.DependencyInjection;
using Network;

namespace App;

public partial class Program
{
	private static IPeerToPeerService peerToPeerService;
	private static IAesCrypto aesCryptoService;
	private static IDhKeyExchange dhKeyExchangeService;
	private static IHkdf hkdfService;

	private Channel<byte[]> _incomingMessages = Channel.CreateUnbounded<byte[]>();

	private byte[] _aesKey;

	public Program(
		IPeerToPeerService p2p,
		IAesCrypto aes,
		IDhKeyExchange diffie,
		IHkdf hkdf
	)
	{
		peerToPeerService = p2p;
		aesCryptoService = aes;
		dhKeyExchangeService = diffie;
		hkdfService = hkdf;
	}

	public static async Task Main()
	{
		using ServiceProvider provider = IoC.Build();
		Program program = ActivatorUtilities.CreateInstance<Program>(provider);

		await program.RunAsync();
	}

	public async Task RunAsync()
	{
		peerToPeerService.DataReceived += data =>
		{
			_incomingMessages.Writer.TryWrite(data);
		};

		peerToPeerService.PeerLost += async () =>
		{
			await Setup();
		};

		await Setup();

		string clearText = "Hello from " + Environment.MachineName + "!";

		Console.WriteLine($"Cleartext: {clearText}");

		EncryptedData data = await Encrypt(MessageType.Text, Encoding.UTF8.GetBytes(clearText));

		Console.WriteLine($"Encryption completed: {Convert.ToHexString(data.Cipher)}");

		// Package IV + ciphertext.
		byte[] packet = data.ToPacket();

		Console.WriteLine("Sending encrypted message...");

		await peerToPeerService.SendAsync(packet);

		Console.WriteLine("Encrypted message sent!");

		byte[] decrypted = await Decrypt();

		Console.WriteLine($"Received message after decryption: {Encoding.UTF8.GetString(decrypted)}");

		CryptographicOperations.ZeroMemory(_aesKey);
	}

	public async Task Setup()
	{
		await WaitForPeer();
		_aesKey = await PerformKeyExchange();
	}

	public async Task WaitForPeer()
	{
		try
		{
			peerToPeerService.Start();
		} catch (InvalidOperationException) { }
		
		Console.WriteLine("Waiting for peer discovery...");
		
		while (peerToPeerService.PeerAddress == null)
		{
			await peerToPeerService.BroadcastAsync();
			await Task.Delay(1000);
		}

		Console.WriteLine($"Peer found: {peerToPeerService.PeerAddress}");
	}

	public async Task<byte[]> PerformKeyExchange()
	{
		Console.WriteLine("Generating Diffie-Hellman keys...");

		BigInteger privateKey = dhKeyExchangeService.GeneratePrivateKey();

		BigInteger publicKey =
			dhKeyExchangeService.GeneratePublicKey(privateKey);

		byte[] publicKeyBytes =
			publicKey.ToByteArray(
				isUnsigned: true,
				isBigEndian: true);

		Console.WriteLine("Public key generated.");
		Console.WriteLine("Sending public key...");

		await peerToPeerService.SendAsync(publicKeyBytes);

		Console.WriteLine("Public key sent. Waiting for peer...");

		byte[] remotePublicKeyBytes = await _incomingMessages.Reader.ReadAsync();

		BigInteger remotePublicKey =
			new BigInteger(
				remotePublicKeyBytes,
				isUnsigned: true,
				isBigEndian: true);

		Console.WriteLine("Peer public key received.");

		BigInteger sharedSecret =
			dhKeyExchangeService.DeriveSharedSecret(
				privateKey,
				remotePublicKey);

		Console.WriteLine($"Shared secret derived: {sharedSecret.ToString("X")}");

		// Derive AES key.
		byte[] aesKey = hkdfService.DeriveKey(sharedSecret);

		Console.WriteLine($"Derived AES key: {Convert.ToHexString(aesKey)}");
		Console.WriteLine($"AES key length: {aesKey.Length} bytes");

		return aesKey;
	}

	public async Task<EncryptedData> Encrypt(MessageType type, byte[] payload)
	{
		byte[] iv = RandomNumberGenerator.GetBytes(16);

		return new EncryptedData(
			aesCryptoService.Encrypt(
				payload,
				_aesKey,
				iv
			),
			iv,
			type
		);
	}

	public async Task<byte[]> Decrypt()
	{
		Console.WriteLine("Waiting for encrypted message...");

		byte[] receivedPacket =	await _incomingMessages.Reader.ReadAsync();

		if (receivedPacket.Length < 16)
		{
			throw new InvalidOperationException("Invalid encrypted message.");
		}

		byte[] receivedIv =	receivedPacket[..16];
		byte[] receivedCiphertext =	receivedPacket[16..];

		Console.WriteLine($"Received ciphertext: {Convert.ToHexString(receivedCiphertext)}");

		byte[] decrypted = aesCryptoService.Decrypt(
			receivedCiphertext,
			_aesKey,
			receivedIv);

		return decrypted;
	}
}
