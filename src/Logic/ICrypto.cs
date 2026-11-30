namespace Logic;

public interface ICrypto
{
	public EncryptedData Encrypt(MessageType type, byte[] payload);
	public byte[] Decrypt(byte[] message);
	public byte[] Key { get; set; }
}
