namespace Logic;

public interface IChatService
{
	public Task SendTextMessage(string clearText);
	public Task InitializeAsync();
	public Task<byte[]> DecryptNext();
	public event Action<string> Log;
}
