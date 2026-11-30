namespace Logic;

public interface IAesCrypto
{
	public EncryptedData Encrypt(MessageType type, byte[] payload);
	public byte[] Decrypt(byte[] message);
	public byte[] Key { get; set; }
}
