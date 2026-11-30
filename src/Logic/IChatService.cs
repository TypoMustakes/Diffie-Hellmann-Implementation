namespace Logic;

public interface IChatService
{
	public Task SendTextMessage(string clearText);
	public Task InitializeAsync();
	public Task<byte[]> DecryptTextMessage(byte[] message);
	public event Action<string> Log;
	public event Action<string> NewTextMessage;
}
