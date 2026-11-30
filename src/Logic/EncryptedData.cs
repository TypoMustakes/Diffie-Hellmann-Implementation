namespace Logic;

public class EncryptedData
{
	public byte[] Cipher { get; }
	public byte[] Iv { get; }
	public byte[] Type;

	public EncryptedData(byte[] cipher, byte[] iv, MessageType type)
	{
		Cipher = cipher;
		Iv = iv;
		Type = new byte[] { (byte)type };
	}

	public byte[] ToPacket()
	{
		byte[] packet = new byte[Iv.Length + Cipher.Length + Type.Length];
		Buffer.BlockCopy(Iv, 0, packet, 0, Iv.Length);
		Buffer.BlockCopy(Type, 0, packet, Iv.Length, Type.Length);
		Buffer.BlockCopy(Cipher, 0, packet, Type.Length + Iv.Length, Cipher.Length);
		return packet;
	}
}
