namespace App;

public class EncryptedData
{
	public byte[] Cipher { get; }
	public byte[] Iv { get; }
	
	public EncryptedData(byte[] cipher, byte[] iv)
	{
		Cipher = cipher;
		Iv = iv;
	}

	public byte[] ToPacket()
	{
		byte[] packet = new byte[Iv.Length + Cipher.Length];
		Buffer.BlockCopy(Iv, 0, packet, 0, Iv.Length);
		Buffer.BlockCopy(Cipher, 0, packet, Iv.Length, Cipher.Length);
		return packet;
	}
}
