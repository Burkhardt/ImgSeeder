using OsLib;
using RaiImage;

namespace Iorg.Tests;

public sealed class RenditionTests : IDisposable
{
	private readonly RaiPath scratch = (Os.TempDir / ("cr123-" + Guid.NewGuid().ToString("N"))).mkdir();
	private const string Id = "RBVista26_201";
	private static RaiSystemResult Run(params string[] args) =>
		IorgCommand.ForManagedAssembly(new RaiFile(new RaiPath(AppContext.BaseDirectory), "ImgSeeder.dll")).Run(args);

	private static void Ok(params string[] args)
	{
		var result = Run(args);
		Assert.True(result.ExitCode == 0, result.StandardError + result.StandardOutput);
	}

	private static RaiFile Seed(RaiPath dir, string name, string value)
	{
		var file = new TextFile(dir, name, ext: null);
		file.WriteAllText(value);
		return file;
	}

	private static string[] Names(RaiPath dir) => dir.EnumerateFiles("*").Select(f => f.NameWithExtension).Order().ToArray();

	[Fact]
	public void PromoteReplaceAndCleanPreserveSiblingsAndSource()
	{
		var tree = (scratch / "Demo").mkdir();
		var folder = new ItemTreePath(tree, Id).SubdirRoot.mkdir();
		var main = Seed(folder, Id + ".mp4", "long original video");
		var poster = Seed(folder, Id + "_Poster.jpg", "old poster");
		var video = Seed(folder, Id + "_Daylight.mp4", "short");
		var image = Seed(folder, Id + "_Daylight_Poster.jpg", "new");
		var siblings = new[] { "_Cinema.mp4", "_Daylight2.mp4", "_Cinema_Poster.jpg", ".meta.json" }
			.Select(s => Seed(folder, Id + s, s)).ToDictionary(f => f, f => f.ReadAllBytes());
		var names = Names(folder);
		var oldPoster = poster.ReadAllBytes();
		string[] target = [Id, "-r", tree.FullPath, "--rendition", "Daylight"];
		Ok(["promote", .. target]);
		Assert.Equal(video.ReadAllBytes(), main.ReadAllBytes());
		Assert.Equal(oldPoster, poster.ReadAllBytes());
		Ok(["promote", .. target, "--poster"]);
		Assert.Equal(image.ReadAllBytes(), poster.ReadAllBytes());
		var imageBytes = image.ReadAllBytes();
		var replacement = Seed(scratch, Id + ".mp4", "x");
		Ok("organize", "--replace", "--exact-id", Id, "-r", tree.FullPath, "-s", replacement.FullName, "--json");
		Assert.Equal(replacement.ReadAllBytes(), main.ReadAllBytes());
		Ok(["clean", .. target, "--poster"]);
		Assert.Equal(names, Names(folder));
		Ok(["clean", .. target, "--poster", "--force"]);
		Assert.Equal(names.Except([video.NameWithExtension, image.NameWithExtension]), Names(folder));
		Assert.Equal(replacement.ReadAllBytes(), main.ReadAllBytes());
		Assert.Equal(imageBytes, poster.ReadAllBytes());
		foreach (var (file, bytes) in siblings) Assert.Equal(bytes, file.ReadAllBytes());
	}

	[Fact]
	public void MissingPosterAndInvalidOptionsFailBeforeAnyMutation()
	{
		var tree = (scratch / "Demo").mkdir();
		var folder = new ItemTreePath(tree, Id).SubdirRoot.mkdir();
		var video = Seed(folder, Id + "_Night.mov", "movie");
		var source = Seed(scratch, Id + ".mov", "other");
		string[] target = [Id, "-r", tree.FullPath, "--rendition", "Night", "--ext", "mov"];
		Assert.NotEqual(0, Run(["promote", .. target, "--poster"]).ExitCode);
		Assert.NotEqual(0, Run(["clean", .. target, "--poster", "--force"]).ExitCode);
		Assert.NotEqual(0, Run(["clean", .. target, "--image", "1", "--force"]).ExitCode);
		Assert.NotEqual(0, Run("clean", Id, "-r", tree.FullPath, "--poster", "--force").ExitCode);
		Assert.NotEqual(0, Run("promote", Id, "-r", tree.FullPath, "--rendition", "../bad").ExitCode);
		foreach (var input in new[] { source.FullName, scratch.FullPath })
			Assert.NotEqual(0, Run("organize", "--replace", "--exact-id", Id, "-r", tree.FullPath, "-s", input).ExitCode);
		Assert.Equal([video.NameWithExtension], Names(folder));
		Ok(["promote", .. target]);
		Assert.Equal(video.ReadAllBytes(), new RaiFile(folder, Id + ".mov").ReadAllBytes());
		var poster = Seed(folder, Id + "_Night_Poster.jpg", "keep");
		Ok(["clean", .. target, "--force"]);
		Assert.True(poster.Exists());
		Assert.False(video.Exists());
	}

	[Fact]
	public void EmptyInputsAndUnrelatedNamesCannotOverwriteExistingMedia()
	{
		var tree = (scratch / "Demo").mkdir();
		var folder = new ItemTreePath(tree, Id).SubdirRoot.mkdir();
		var main = Seed(folder, Id + ".mp4", "original");
		var other = Seed(folder, "RBVista26_202.mp4", "original");
		var original = main.ReadAllBytes();
		Seed(folder, Id + "_Night.mp4", "video");
		Seed(folder, Id + "_Night_Poster.jpg", "");
		Assert.NotEqual(0, Run("promote", Id, "-r", tree.FullPath, "--rendition", "Night", "--poster").ExitCode);
		foreach (var file in new[] { Seed(scratch, main.NameWithExtension, ""), Seed(scratch, other.NameWithExtension, "wrong") })
			Assert.NotEqual(0, Run("organize", "--replace", "--exact-id", Id, "-r", tree.FullPath, "-s", file.FullName).ExitCode);
		Assert.Equal(original, main.ReadAllBytes());
		Assert.Equal(original, other.ReadAllBytes());
	}

	[Fact]
	[Trait("Category", "CloudEffect")]
	public void FlatTestMediaRootHasThreeEquivalentSpellings()
	{
		var cloud = Os.TestMediaCloud;
		if (string.IsNullOrWhiteSpace(cloud) || cloud.Equals(Os.LiveMediaCloud, StringComparison.OrdinalIgnoreCase)
			|| !Os.CloudRoot(cloud).Exists()) Assert.Skip("A separate, accessible TestMediaCloud is required.");
		var name = "iorg-cr123-" + Guid.NewGuid().ToString("N");
		var tree = Os.CloudRoot(cloud) / name;
		var source = Seed(scratch, Id + "_Daylight.mp4", "test");
		try
		{
			Ok("organize", "--exact-id", Id, "-s", source.FullName, "-c", cloud, "-t", name);
			Assert.True(new ImageTreeFile(new ItemTreePath(tree, Id), "Daylight", "mp4").Exists());
			foreach (var scope in new string[][] { [], ["-a", "Domain"], ["-r", "."] })
			{
				var result = Run(["list", "*", "-c", cloud, "-t", name, "--json", .. scope]);
				Assert.True(result.ExitCode == 0, result.StandardError);
				Assert.Equal("[\"" + source.NameWithExtension + "\"]", result.StandardOutput.Trim());
			}
		}
		finally { if (tree.Exists()) tree.rmdir(depth: 8, deleteFiles: true); }
	}

	public void Dispose() => scratch.rmdir(depth: 8, deleteFiles: true);
}
