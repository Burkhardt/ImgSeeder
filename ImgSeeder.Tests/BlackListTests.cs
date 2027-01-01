using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using JsonPit;
using OsLib;
using RaiImage;

namespace Iorg.Tests;

[Collection("Import commands")]
public sealed class BlackListTests : IDisposable
{
	private readonly RaiPath root = (Os.TempDir / ("cr127-" + Guid.NewGuid().ToString("N"))).mkdir();
	private RaiPath PolicyRoot => root / "BlackList";
	private RaiPath Tree => root / "Image";
	private RaiPath Source => (root / "Source").mkdir();
	private static readonly byte[] Blocked = [1, 2, 3];
	private static readonly byte[] Allowed = [5, 6, 7];
	private static string Id(byte[] data) => Convert.ToHexStringLower(SHA256.HashData(data));
	public void Dispose() => root.rmdir(depth: 10, deleteFiles: true);

	private void Seed()
	{
		using var pit = new Pit(PolicyRoot.mkdir(), readOnly: false, unflagged: true);
		pit.Add(new PitItem(Id(Blocked)));
		pit.Add(new PitItem(Id(Allowed)));
		Assert.True(pit.Delete(Id(Allowed), backDate: false));
		pit.Save();
	}

	private RaiSystemResult Import(string source, params string[] options) =>
		LocalImport.Organize(PolicyRoot, ["-s", source, "-r", Tree.FullPath, "-t", "Demo", "--json", .. options]);

	[Theory]
	[InlineData(null)]
	[InlineData("")]
	[InlineData("[")]
	[InlineData("{}")]
	[InlineData("[[1]]")]
	public void InvalidPolicyAbortsBeforeAnyOutput(string? corrupt)
	{
		new RaiFile(Source, "Solo_5.jpg").WriteNewDurable(Allowed);
		if (corrupt != null)
		{
			var canonical = new PitFile(PolicyRoot.mkdir(), "BlackList");
			new TextFile(canonical.FullName).WriteAllText(corrupt);
		}
		var output = new RaiFile(root, "receipt.json");
		var run = Import(Source.FullPath, "--out", output.FullName);
		Assert.False(output.Exists());
		Assert.NotEqual(0, run.ExitCode);
		Assert.Contains("BlackList", run.StandardError);
		Assert.False(Tree.Exists());
	}

	[Fact]
	public void PendingPolicyIsAppliedReadOnlyAndUnreadableChangeStopsTheBatch()
	{
		LocalImport.EmptyPit(root);
		RaiFile change;
		using (var pit = new Pit(PolicyRoot, readOnly: false, unflagged: true))
			change = pit.CreateChangeFile(new PitItem(Id(Blocked)), "Peer-tests-4242");
		var original = change.ReadAllBytes();
		new RaiFile(Source, "Solo_5.jpg").WriteNewDurable(Blocked);
		var run = Import(Source.FullPath);
		Assert.True(run.Succeeded, run.StandardError);
		Assert.Contains("Blacklisted", run.StandardOutput);
		Assert.Equal(original, change.ReadAllBytes());
		Assert.Empty(PolicyRoot.EnumerateFiles("*.flag"));
		Assert.Empty(PolicyRoot.EnumerateFiles("*.receipt"));
		Assert.False(Tree.Exists());

		new TextFile(change.FullName).WriteAllText("[");
		new RaiFile(Source, "Trio_5.jpg").WriteNewDurable(Allowed);
		run = Import(Source.FullPath);
		Assert.NotEqual(0, run.ExitCode);
		Assert.Contains("BlackList", run.StandardError);
		Assert.False(Tree.Exists());
	}

	[Fact]
	public void EmptyPolicyPermitsDistinctShortNames()
	{
		LocalImport.EmptyPit(root);
		foreach (var name in new[] { "Solo_5.jpg", "Trio_5.jpg", "S_1.jpg", "Album_5.jpg" })
			new RaiFile(Source, name).WriteNewDurable(Allowed);
		var run = Import(Source.FullPath);
		Assert.True(run.Succeeded, run.StandardError);
		foreach (var id in new[] { "Solo", "Trio", "S", "Album" })
		{
			var bucket = new ItemTreePath(Tree / "Demo", id);
			Assert.Equal(id + (id == "S" ? "_001.jpg" : "_005.jpg"), Assert.Single(bucket.SelectFiles()).NameWithExtension);
		}
	}

	[Fact]
	public void ExclusionsPreserveSourceMasterDerivativesAndPolicy()
	{
		Seed();
		var canonical = new PitFile(PolicyRoot, "BlackList");
		var before = canonical.ReadAllBytes();
		var source = new RaiFile(Source, "Solo_5.jpg");
		source.WriteNewDurable(Blocked);
		var bucket = new ItemTreePath(Tree / "Demo", "Solo").SubdirRoot.mkdir();
		var master = new RaiFile(bucket, "Solo_005.jpg");
		var derivative = new RaiFile(bucket, "Solo_005_Large.webp");
		master.WriteNewDurable(Allowed);
		derivative.WriteNewDurable(Allowed);
		var run = Import(source.FullName, "--move");
		Assert.True(run.Succeeded, run.StandardError);
		using var json = JsonDocument.Parse(run.StandardOutput);
		var summary = json.RootElement.GetProperty("Summary");
		Assert.Equal(0, summary.GetProperty("Copied").GetInt32());
		Assert.Equal(1, summary.GetProperty("Skipped").GetInt32());
		var entry = json.RootElement.GetProperty("Exceptions")[0];
		Assert.Equal("Solo_5.jpg", entry.GetProperty("SourceEntry").GetString());
		Assert.Equal("Blacklisted", entry.GetProperty("Reason").GetString());
		Assert.Equal("Skipped", entry.GetProperty("Status").GetString());
		Assert.Equal(Blocked, source.ReadAllBytes());
		Assert.Equal(Allowed, master.ReadAllBytes());
		Assert.Equal(Allowed, derivative.ReadAllBytes());
		Assert.Empty(PolicyRoot.EnumerateFiles("*.flag"));
		Assert.Equal(before, canonical.ReadAllBytes());

		var replace = Import(source.FullName, "--exact-id", "Solo", "--replace");
		Assert.True(replace.Succeeded, replace.StandardError);
		Assert.Contains("Blacklisted", replace.StandardOutput);
		Assert.False(new RaiFile(bucket, "Solo_5.jpg").Exists());

		var clean = LocalImport.Run(["clean", "Solo", "-i", "5", "-r", (Tree / "Demo").FullPath, "--force"]);
		Assert.True(clean.Succeeded, clean.StandardError);
		Assert.False(master.Exists() || derivative.Exists());
		Assert.Equal(before, canonical.ReadAllBytes());
	}

	[Fact]
	public void ArchiveExclusionsUseMemberBytesAndOriginalNamesAndIgnoreDeletedIds()
	{
		Seed();
		var file = new RaiFile(Source, "bundle.zip");
		using (var archive = new ZipArchive(file.OpenNew(), ZipArchiveMode.Create))
		{
			foreach (var name in new[] { "nested/Solo_5.jpg", "nested/Solo_005.jpg", "Trio_5.jpg" })
			{
				using var member = archive.CreateEntry(name).Open();
				member.Write(name.StartsWith("nested/") ? Blocked : Allowed);
			}
		}
		var run = Import(file.FullName);
		Assert.True(run.Succeeded, run.StandardError);
		using var json = JsonDocument.Parse(run.StandardOutput);
		var summary = json.RootElement.GetProperty("Summary");
		Assert.Equal(1, summary.GetProperty("Copied").GetInt32());
		Assert.Equal(2, summary.GetProperty("Skipped").GetInt32());
		Assert.Equal(new[] { "nested/Solo_005.jpg", "nested/Solo_5.jpg" },
			json.RootElement.GetProperty("Exceptions").EnumerateArray()
				.Where(e => e.GetProperty("Reason").GetString() == "Blacklisted")
				.Select(e => e.GetProperty("SourceEntry").GetString()));
	}
}
