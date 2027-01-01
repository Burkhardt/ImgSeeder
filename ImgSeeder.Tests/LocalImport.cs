using JsonPit;
using OsLib;

namespace Iorg.Tests;

// Run the same command handler with a real, isolated local policy pit.
// No public switch, environment override or modification of cloud configuration.
internal static class LocalImport
{
	internal static RaiPath EmptyPit(RaiPath root)
	{
		var directory = root / "BlackList";
		if (!directory.Exists())
		{
			using var pit = new Pit(directory.mkdir(), readOnly: false, unflagged: true);
			pit.Save(force: true);
		}
		return directory;
	}

	internal static RaiSystemResult Run(string[] args)
	{
		if (args.FirstOrDefault() != "organize" || args.Contains("--help"))
			return IorgCommand.ForManagedAssembly(new RaiFile(new RaiPath(AppContext.BaseDirectory), "ImgSeeder.dll")).Run(args);
		var root = (Os.TempDir / ("iorg-policy-" + Guid.NewGuid().ToString("N"))).mkdir();
		try { return Organize(EmptyPit(root), args[1..]); }
		finally { root.rmdir(depth: 8, deleteFiles: true); }
	}

	internal static RaiSystemResult Organize(RaiPath directory, params string[] args)
	{
		var stdout = Console.Out;
		var stderr = Console.Error;
		using var output = new StringWriter();
		using var error = new StringWriter();
		try
		{
			Console.SetOut(output);
			Console.SetError(error);
			var code = ImgSeeder.Program.RunCommand("organize", args, directory);
			return new RaiSystemResult { ExitCode = code, StandardOutput = output.ToString(),
				StandardError = error.ToString(), Output = output.ToString() + error };
		}
		finally
		{
			Console.SetOut(stdout);
			Console.SetError(stderr);
		}
	}
}
