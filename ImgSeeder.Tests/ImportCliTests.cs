using System.IO.Compression;
using System.Text.Json;
using OsLib;

namespace Iorg.Tests;

public sealed class ImportCliTests : IDisposable
{
	private readonly string root = new RaiFile(new RaiPath(Os.TempDir.FullPath), "RAIkeep-import-cli-" + Guid.NewGuid().ToString("N")).FullName;
	private static readonly byte[] Photo = Convert.FromBase64String("/9j/4QBoRXhpZgAASUkqAAgAAAACADIBAgAUAAAAOAAAAGmHBAABAAAAJgAAAAAAAAABAAOQAgAUAAAATAAAAAAAAAAyMDI2OjA5OjI4IDIwOjI0OjMxADIwMjY6MDk6MjggMTc6NDA6MzEA/+AAEEpGSUYAAQEAAAEAAQAA/9sAQwADAgICAgIDAgICAwMDAwQGBAQEBAQIBgYFBgkICgoJCAkJCgwPDAoLDgsJCQ0RDQ4PEBAREAoMEhMSEBMPEBAQ/8AACwgAAgACAQERAP/EABQAAQAAAAAAAAAAAAAAAAAAAAn/xAAUEAEAAAAAAAAAAAAAAAAAAAAA/9oACAEBAAA/ACqf/9k=");

	[Fact]
	public void ExactPlacement_PreservesRitasSetAndReportsEveryDestination()
	{
		var scratch = new RaiPath(root).mkdir();
		var source = (scratch / "scratch").mkdir();
		var tree = scratch / "Image";
		string[] names = ["RBVist2601.mp4", "RBVist2601_Daylight.mp4", "RBVist2601_Poster.jpg", "RBVist2601.meta.json"];
		foreach (var name in names) new TextFile(source, name, ext: null).WriteAllText(name);
		string[] args = ["organize", "-s", source.FullPath, "-r", tree.FullPath, "-t", "Vanguard", "--exact-id", "RBVist2601", "--json"];
		var legacy = scratch / "CameraRoll";
		var normal = Run("organize", "-s", source.FullPath, "-r", legacy.FullPath, "-t", "Vanguard", "--json");
		Assert.True(normal.ExitCode == 0, normal.StandardError);
		Assert.True(new RaiFile(legacy / "Vanguard" / "RBVist" / "RBVist", "RBVist_2601.mp4").Exists());
		Assert.True(new RaiFile(legacy / "Vanguard" / "RBVist26" / "RBVist2601", "RBVist2601Poster_001.jpg").Exists());

		foreach (var status in new[] { "Copied", "Updated" })
		{
			var result = Run(args);
			Assert.True(result.ExitCode == 0, result.StandardError);
			using var receipt = JsonDocument.Parse(result.StandardOutput);
			var files = receipt.RootElement.GetProperty("Files");
			Assert.Equal(names.Length, files.GetArrayLength());
			foreach (var name in names)
			{
				var row = files.EnumerateArray().Single(f => f.GetProperty("SourceEntry").GetString() == name);
				Assert.Equal("RBVist2601", row.GetProperty("ItemId").GetString());
				Assert.Equal("Vanguard/RBVist26/RBVist2601/" + name, row.GetProperty("ItemTreePath").GetString());
				Assert.Equal(status, row.GetProperty("Status").GetString());
				var placed = new RaiFile(tree / "Vanguard" / "RBVist26" / "RBVist2601", name);
				Assert.Equal(new RaiFile(source, name).ReadAllBytes(), placed.ReadAllBytes());
			}
			new TextFile(source, names[1], ext: null).WriteAllText("short");
		}
	}

	[Theory]
	[InlineData("SDSU26_001", "SDSU26_001.jpg")]
	[InlineData("TestPoster", "TestPoster.jpg")]
	[InlineData("RBVista26_201", "RBVista26_201_Concert.mp4")]
	[InlineData("RBVist26", "RBVist26_album.json")]
	[InlineData("RBVist2601", "RBVist2601_Daylight_Poster.jpg")]
	[InlineData("RBVist2601", "RBVist2601_123_1080p.m4s")]
	[InlineData("RBVist2601", "RBVist2601.mpd")]
	[InlineData("RBVist2601", "RBVist2601.m3u8")]
	[InlineData("RBVist2601", "RBVist2601_en.vtt")]
	public void ExactPlacement_UsesStorageIdAndOriginalLeaf(string id, string name)
	{
		var scratch = new RaiPath(root).mkdir();
		var source = new TextFile(scratch, name, ext: null);
		source.WriteAllText("payload");
		var tree = scratch / "Image";
		var result = Run("organize", "-s", source.FullName, "-r", tree.FullPath, "-t", "Demo", "--exact-id", id, "--json");
		Assert.True(result.ExitCode == 0, result.StandardError);
		var home = new RaiImage.ItemTreePath(tree / "Demo", id);
		Assert.Equal(source.ReadAllBytes(), new RaiFile(home.SubdirRoot, name).ReadAllBytes());
		using var receipt = JsonDocument.Parse(result.StandardOutput);
		Assert.Equal(id, receipt.RootElement.GetProperty("Files")[0].GetProperty("ItemId").GetString());
	}

	[Fact]
	public void ExactPlacement_RejectsAmbiguousOrUnsafeIdsBeforeCopy()
	{
		var scratch = new RaiPath(root).mkdir();
		var source = new TextFile(scratch, "TestPoster.jpg", ext: null);
		source.WriteAllText("payload");
		var tree = scratch / "Image";
		string[] args = ["organize", "-s", source.FullName, "-r", tree.FullPath, "-t", "Demo", "--exact-id"];
		Assert.NotEqual(0, Run([.. args, "../escape"]).ExitCode);
		Assert.NotEqual(0, Run([.. args, "TestPoster", "--item-id", "RBVist26"]).ExitCode);
		Assert.NotEqual(0, Run([.. args, "TestPoster", "--exact-id", "Other"]).ExitCode);
		Assert.False(tree.Exists());
		Assert.Contains("--exact-id", Run("organize", "--help").StandardOutput);
	}

	[Fact]
	public void Organize_AlbumJson_RoutesTo8CharAlbumDirectory()
	{
		var scratch = new RaiPath(root);
		scratch.mkdir();
		var catalog = new TextFile(scratch, "album.json", ext: null);
		catalog.WriteAllText("{}");
		var tree = scratch / "Image";
		string[] args = ["organize", "--source", catalog.FullName, "--root", tree.FullPath,
			"--subscriber", "Vanguard", "--item-id", "RBVist26", "--json"];
		var result = Run(args);
		Assert.Equal(0, result.ExitCode);
		using var receipt = JsonDocument.Parse(result.StandardOutput);
		Assert.Equal("Vanguard/RBVist26/album.json", receipt.RootElement.GetProperty("Files")[0].GetProperty("ItemTreePath").GetString());
		Assert.Equal("{}", new TextFile(tree / "Vanguard" / "RBVist26", "album.json", ext: null).ReadAllText());
		Assert.NotEqual(0, Run([.. args, "--no-overwrite"]).ExitCode);
		Assert.DoesNotContain("--no-overwrite", Run("--help").StandardOutput);
		Assert.DoesNotContain("--no-overwrite", Run("organize", "--help").StandardOutput);
	}

	[Fact]
	public void Organize_NamedAlbumCatalog_UsesAlbumItemHome()
	{
		var scratch = new RaiPath(root).mkdir();
		var catalog = new TextFile(scratch, "PointL26_album.json", ext: null);
		catalog.WriteAllText("{\"title\":\"Point L\"}");
		var tree = scratch / "Image";
		var result = Run("organize", "--source", catalog.FullName, "--root", tree.FullPath,
			"--subscriber", "Vanguard", "--json");

		Assert.Equal(0, result.ExitCode);
		using var receipt = JsonDocument.Parse(result.StandardOutput);
		var file = receipt.RootElement.GetProperty("Files")[0];
		Assert.Equal("PointL26", file.GetProperty("ItemId").GetString());
		Assert.Equal("Vanguard/PointL26/PointL26/PointL26_album.json", file.GetProperty("ItemTreePath").GetString());
		var copy = new RaiFile(tree / "Vanguard" / "PointL26" / "PointL26", catalog.NameWithExtension);
		Assert.Equal(catalog.ReadAllBytes(), copy.ReadAllBytes());
	}

	[Fact]
	public void ZipReceiptUsesExistingRaiImageNamingAndSupportsExifOnBothVerbs()
	{
		new RaiPath(root).mkdir();
		var zipPath = new RaiFile(new RaiPath(root), "photos.zip").FullName;
		using (var zip = new ZipArchive(new RaiFile(zipPath).OpenNew(), ZipArchiveMode.Create))
		using (var stream = zip.CreateEntry("nested/Customer_Order_Sheet_0001.jpg").Open()) stream.Write(Photo);
		var images = new RaiFile(new RaiPath(root), "images").FullName;
		var import = Run("organize", "--source", zipPath, "--root", images, "--tenant", "Customer", "--import-id", "Photos001", "--json", "--debug", "--exif", "DateTimeOriginal,DateTime");
		Assert.Equal(0, import.ExitCode);
		using var receipt = JsonDocument.Parse(import.StandardOutput);
		var row = receipt.RootElement.GetProperty("Files")[0];
		Assert.Equal("CustomerOrderSheet", row.GetProperty("ItemId").GetString());
		Assert.Equal(1, row.GetProperty("ImageNumber").GetInt32());
		Assert.Equal("Customer/CustomerOr/CustomerOrderSheet_001.jpg", row.GetProperty("RelativePath").GetString());
		Assert.Equal("2026:09:28 17:40:31", row.GetProperty("Exif").GetProperty("Unconverted").GetProperty("DateTimeOriginal").GetString());
		Assert.Contains("OffsetTimeOriginal", import.StandardError);
		var list = Run("list", "CustomerOrderSheet*", "--root", images, "--tenant", "Customer", "--exif", "DateTimeOriginal", "--json");
		Assert.Equal(0, list.ExitCode);
		using var metadata = JsonDocument.Parse(list.StandardOutput);
		Assert.Equal(row.GetProperty("Exif").GetProperty("Unconverted").GetProperty("DateTimeOriginal").GetString(),
			metadata.RootElement[0].GetProperty("Exif").GetProperty("Unconverted").GetProperty("DateTimeOriginal").GetString());
		var repeat = Run("organize", "--source", zipPath, "--root", images, "--tenant", "Customer", "--import-id", "Photos001", "--json");
		Assert.Equal(0, repeat.ExitCode);
		using var again = JsonDocument.Parse(repeat.StandardOutput);
		Assert.Equal(1, again.RootElement.GetProperty("Summary").GetProperty("Updated").GetInt32());
	}

	[Fact]
	public void InvalidSourceProducesFailedJsonAndStderrWithoutImages()
	{
		var run = Run("organize", "--source", new RaiFile(new RaiPath(root), "missing.zip").FullName, "--root", new RaiFile(new RaiPath(root), "images").FullName, "--tenant", "Customer", "--import-id", "Photos001", "--json");
		Assert.Equal(1, run.ExitCode);
		using var receipt = JsonDocument.Parse(run.StandardOutput);
		Assert.False(receipt.RootElement.TryGetProperty("Status", out _));
		Assert.NotEmpty(receipt.RootElement.GetProperty("Error").GetString()!);
		Assert.NotEmpty(run.StandardError);
		Assert.False(new RaiPath(new RaiFile(new RaiPath(root), "images").FullName).Exists());
	}

	[Fact]
	public void SingleVideoFileWritesMachineCleanReceiptAndCanMoveScratchSource()
	{
		new RaiPath(root).mkdir();
		var source = new RaiFile(new RaiPath(root), "Server-Clip-001.mp4").FullName;
		new TextFile(source).WriteAllText("video bytes");
		var images = new RaiFile(new RaiPath(root), "images").FullName;

		var run = Run("organize", "--source", source, "--root", images,
			"--tenant", "Customer", "--move", "--json");

		Assert.Equal(0, run.ExitCode);
		Assert.False(new RaiFile(source).Exists());
		using var receipt = JsonDocument.Parse(run.StandardOutput);
		Assert.Equal(3, receipt.RootElement.GetProperty("ReceiptVersion").GetInt32());
		Assert.Equal(1, receipt.RootElement.GetProperty("Summary").GetProperty("Copied").GetInt32());
		Assert.False(receipt.RootElement.TryGetProperty("Exceptions", out _));
		var entry = receipt.RootElement.GetProperty("Files")[0];
		Assert.Equal("mp4", entry.GetProperty("Ext").GetString());
		Assert.Equal("Customer/ServerCl/ServerClip/ServerClip_001.mp4", entry.GetProperty("ItemTreePath").GetString());
		Assert.Equal(11, entry.GetProperty("SizeBytes").GetInt64());
		Assert.Equal("Copied", entry.GetProperty("Status").GetString());
		var listed = Run("list", "*.mp4", "--root", images, "--tenant", "Customer", "--json");
		Assert.Equal(0, listed.ExitCode);
		Assert.Equal("ServerClip_001.mp4", JsonDocument.Parse(listed.StandardOutput).RootElement[0].GetString());
	}

	[Fact]
	public void MoveRejectsArchiveAndPreservesSource()
	{
		new RaiPath(root).mkdir();
		var zipPath = new RaiFile(new RaiPath(root), "archive.zip").FullName;
		using (var zip = new ZipArchive(new RaiFile(zipPath).OpenNew(), ZipArchiveMode.Create))
		using (var stream = zip.CreateEntry("Server-Clip-001.mp4").Open()) stream.WriteByte(1);

		var run = Run("organize", "--source", zipPath, "--root", new RaiFile(new RaiPath(root), "images").FullName,
			"--tenant", "Customer", "--move", "--json");

		Assert.Equal(1, run.ExitCode);
		Assert.Empty(run.StandardOutput);
		Assert.Contains("--move is only supported for single-file sources", run.StandardError);
		Assert.True(new RaiFile(zipPath).Exists());
		Assert.False(new RaiPath(new RaiFile(new RaiPath(root), "images").FullName).Exists());
	}

	[Theory]
	[InlineData("-o")]
	[InlineData("--out")]
	[InlineData("--receipt")]
	public void OrganizeGeneratesReceiptIdAndWritesOutputFileWithShortSourceOption(string outputOption)
	{
		new RaiPath(root).mkdir();
		var zipPath = new RaiFile(new RaiPath(root), "photos.zip").FullName;
		using (var zip = new ZipArchive(new RaiFile(zipPath).OpenNew(), ZipArchiveMode.Create))
		using (var stream = zip.CreateEntry("Order-Sheet-26-10.jpg").Open()) stream.Write(Photo);
		var receiptPath = new RaiFile((new RaiPath(root) / ("receipts")), "import.json").FullName;

		var run = Run("organize", "-s", zipPath, "--root", new RaiFile(new RaiPath(root), "images").FullName,
			"--tenant", "Customer", outputOption, receiptPath);

		Assert.Equal(0, run.ExitCode);
		Assert.True(new RaiFile(receiptPath).Exists());
		using var receipt = JsonDocument.Parse(new TextFile(receiptPath).ReadAllText());
		Assert.StartsWith("Import_", receipt.RootElement.GetProperty("Id").GetString());
		Assert.Equal("OrderSheet26", receipt.RootElement.GetProperty("Exceptions")[0].GetProperty("ItemId").GetString());
		Assert.Equal(receipt.RootElement.GetRawText(), JsonDocument.Parse(run.StandardOutput).RootElement.GetRawText());
	}

	[Fact]
	public void NumericStemAndSingleNumberResolveToDistinctImportDestinations()
	{
		new RaiPath(root).mkdir();
		var zipPath = new RaiFile(new RaiPath(root), "distinct.zip").FullName;
		using (var zip = new ZipArchive(new RaiFile(zipPath).OpenNew(), ZipArchiveMode.Create))
		{
			foreach (var name in new[] { "Order-Sheet-26-10.jpg", "Order-Sheet-26.jpg" })
				using (var stream = zip.CreateEntry(name).Open()) stream.Write(Photo);
		}

		var run = Run("organize", "--source", zipPath, "--root", new RaiFile(new RaiPath(root), "images").FullName,
			"--tenant", "Customer", "--json");

		Assert.Equal(0, run.ExitCode);
		using var receipt = JsonDocument.Parse(run.StandardOutput);
		Assert.Equal(2, receipt.RootElement.GetProperty("Summary").GetProperty("Copied").GetInt32());
		Assert.Equal(2, receipt.RootElement.GetProperty("Exceptions").GetArrayLength());
		Assert.Contains("OrderSheet26_010.jpg", run.StandardOutput);
		Assert.Contains("OrderSheet_026.jpg", run.StandardOutput);
	}

	[Fact]
	public void OrganizeOverwritesChangedDestinationAndAddsNewImage()
	{
		new RaiPath(root).mkdir();
		var firstZip = new RaiFile(new RaiPath(root), "first.zip").FullName;
		var changedZip = new RaiFile(new RaiPath(root), "changed.zip").FullName;
		using (var zip = new ZipArchive(new RaiFile(firstZip).OpenNew(), ZipArchiveMode.Create))
		using (var stream = zip.CreateEntry("Order-Sheet-001.jpg").Open()) stream.WriteByte(1);
		using (var zip = new ZipArchive(new RaiFile(changedZip).OpenNew(), ZipArchiveMode.Create))
		{
			using (var stream = zip.CreateEntry("Order-Sheet-001.jpg").Open()) stream.WriteByte(2);
			using (var stream = zip.CreateEntry("Order-Sheet-002.jpg").Open()) stream.WriteByte(3);
		}
		var images = new RaiFile(new RaiPath(root), "images").FullName;
		var first = Run("organize", "--source", firstZip, "--root", images, "--tenant", "Customer", "--json");
		Assert.Equal(0, first.ExitCode);
		var replay = Run("organize", "--source", changedZip, "--root", images, "--tenant", "Customer", "--json");
		Assert.Equal(0, replay.ExitCode);
		using var receipt = JsonDocument.Parse(replay.StandardOutput);
		Assert.Equal(1, receipt.RootElement.GetProperty("Summary").GetProperty("Updated").GetInt32());
		var item = new RaiImage.ItemTreePath(new RaiPath(new RaiFile(new RaiPath(images), "Customer").FullName), "OrderSheet");
		Assert.Equal(new byte[] { 2, 3 }, item.SelectFiles().OrderBy(file => file.NameWithExtension).Select(file => file.ReadAllBytes()[0]).ToArray());
	}

	[Fact]
	public void ArgumentErrorsDoNotPolluteJsonStdout()
	{
		foreach (var args in new[]
		{
			new[] { "organize", "--source", "source.zip", "--root", root, "--out", "" },
			new[] { "organize", "--source", "source.zip", "--root", root, "--json", "--import-id", "{Placeholder}" },
			new[] { "organize", "--source", "source.zip", "--source-url", "https://example.org/archive.zip", "--root", root, "--json", "--import-id", "Photos001" },
			new[] { "clean", "Photo", "--root", root, "--exif", "*" }
		})
		{
			var run = Run(args);
			Assert.Equal(1, run.ExitCode);
			Assert.Empty(run.StandardOutput);
			Assert.NotEmpty(run.StandardError);
		}
	}

	private static RaiSystemResult Run(params string[] args) => IorgCommand.ForManagedAssembly(new RaiFile(new RaiFile(new RaiPath(AppContext.BaseDirectory), "ImgSeeder.dll").FullName)).Run(args);
	public void Dispose() { new RaiPath(root).rmdir(deleteFiles: true); }
}
