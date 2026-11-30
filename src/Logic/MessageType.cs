namespace Logic;

public enum MessageType : byte
{
	//UDP packet, unencrypted, used to perform DH key exchange
	Handshake,

	//TCP packets, all encrypted
	Text, 
	FileStart,
	FileChunk,
	FileEnd
}
