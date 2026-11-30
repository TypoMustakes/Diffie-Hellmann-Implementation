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

		int offset = 0;
		Buffer.BlockCopy(Type, 0, packet, offset, Type.Length);
		offset += Type.Length;
		Buffer.BlockCopy(Iv, 0, packet, offset, Iv.Length);
		offset += Iv.Length;
		Buffer.BlockCopy(Cipher, 0, packet, offset, Cipher.Length);

		return packet;
	}
}
