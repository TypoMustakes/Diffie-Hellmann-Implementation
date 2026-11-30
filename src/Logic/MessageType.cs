namespace Logic;

public enum MessageType : byte
{
	Handshake,
	Text, 
	FileStart,
	FileChunk,
	FileEnd
}
