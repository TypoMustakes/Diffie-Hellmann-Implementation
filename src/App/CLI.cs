using Logic;

namespace App;
public class CLI :ICLI
{
	private IChatService chatService;
	public string Message { get; set; }

	public CLI(IChatService chatService)
	{
		this.chatService = chatService;
	}

	public async Task Home()
	{	
		chatService.Log += (message) => { Console.WriteLine(message); };
		chatService.NewTextMessage += (message) =>
		{
			//Console.WriteLine($"NEW MESSAGE: {message}");
			Message = message;
		};

		await chatService.InitializeAsync();

		string type = String.Empty;
		
		while (type != "3")
		{
			Console.Clear();
			Console.SetCursorPosition(20, 20);
			if (Message != null)
			{
				Console.WriteLine("Recent messages: " + Message);
			}
			Console.SetCursorPosition(20, 50);
			Console.WriteLine("Send a message");
			Console.SetCursorPosition(15, 70);
			Console.WriteLine("[1]TEXT	[2]FILE [3]EXIT");
			type = Console.ReadLine();
			switch (type)
			{
				case "1":
					await Text();
					break;
				case "2":
					await File();
					break;
				case "3":
					break;
				default:
					Console.WriteLine("Invalid input!");
					Thread.Sleep(1000);
					break;
			}
		}
	}

	public async Task File()
	{
		Console.SetCursorPosition(20, 20);
		Console.WriteLine("Enter the path: ");
		string path = Console.ReadLine();
	}

	public async Task Text()
	{
		Console.SetCursorPosition(20, 20);
		Console.WriteLine("Enter the message: ");
		await chatService.SendTextMessage(Console.ReadLine());
	}
}
