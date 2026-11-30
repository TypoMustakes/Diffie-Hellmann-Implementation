using Microsoft.Extensions.DependencyInjection;

namespace App;

public partial class Program
{
	private ICLI cli;
	public Program(ICLI cli) => this.cli = cli;
	
	public static async Task Main()
	{
		using ServiceProvider provider = IoC.Build();
		Program program = ActivatorUtilities.CreateInstance<Program>(provider);
		
		program.RunAsync();
	}
	
	public async void RunAsync()
	{
		await cli.Home();
	}
}
