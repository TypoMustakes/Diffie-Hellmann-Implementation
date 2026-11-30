using System.Security.Cryptography;
using System.Text;
using Logic;
using Microsoft.Extensions.DependencyInjection;

namespace App;

public partial class Program
{
	private static IChatService _chatService;

	private const int _fileChunkSize = 64*1024;

	public Program(IChatService chatService) => _chatService = chatService;

	public static async Task Main()
	{
		using ServiceProvider provider = IoC.Build();
		Program program = ActivatorUtilities.CreateInstance<Program>(provider);

		await program.RunAsync();
	}

	public async Task RunAsync()
	{
		_chatService.Log += (message) => { Console.WriteLine(message); };
		_chatService.NewTextMessage += (message) =>
		{
			Console.WriteLine($"NEW MESSAGE: {message}");
		};

		await _chatService.InitializeAsync();
		
		string clearText = "Hello from " + Environment.MachineName + "!";

		await _chatService.SendTextMessage(clearText);
	}
}
