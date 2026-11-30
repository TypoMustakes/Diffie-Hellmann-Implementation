namespace Logic;

public enum MessageType : byte
{
	Text = 1,
	FileStart,
	FileChunk,
	FileEnd
}
