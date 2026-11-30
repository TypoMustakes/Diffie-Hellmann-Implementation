namespace Logic;

public interface IChatService
{
	public string IncomingFilesDirectory { get; set; }

	public Task SendTextMessage(string clearText);
	public Task InitializeAsync();
	public Task SendFileAsync(string filePath);
	
	public event Action<string> Log;
	public event Action<string> NewTextMessage;
	public event Action<string> FileReceived;
}
