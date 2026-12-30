using System.Text.Json;
using DesktopMcp.Protocol;

namespace DesktopMcp.Tests;

public sealed class BridgeConnectionFileTests : IDisposable
{
	private readonly string _appName = $"DesktopMcpTest-{Guid.NewGuid():N}"[..40];

	private string FilePath => BridgeConnectionFile.GetPath(_appName);

	public void Dispose()
	{
		var folder = Path.GetDirectoryName(FilePath)!;
		if (Directory.Exists(folder))
			Directory.Delete(folder, recursive: true);
	}

	private static BridgeConnectionInfo Info(string pipeName) => new(pipeName, "secret", 1, DateTime.UtcNow);

	/// <summary>
	/// Many MCP servers read the file just after the app starts its bridge. That once made the start fail in about 1 of 20 tries.
	/// </summary>
	[Fact]
	public async Task ReadersNeitherBlockTheAppNorSeeHalfAFile()
	{
		BridgeConnectionFile.Write(_appName, Info("first"));
		using var stop = new CancellationTokenSource();
		var readers = Enumerable.Range(0, 2).Select(_ => Task.Run(() =>
		{
			var complete = 0;
			while (!stop.IsCancellationRequested)
			{
				try
				{
					using var stream = new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
					// Throws on half a file, which fails the test.
					Assert.NotNull(JsonSerializer.Deserialize<BridgeConnectionInfo>(stream));
					complete++;
				}
				catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
				{
					// No file at this moment.
				}
			}

			return complete;
		})).ToArray();

		for (var i = 0; i < 500; i++)
			BridgeConnectionFile.Write(_appName, Info($"pipe-{i}"));

		await stop.CancelAsync();
		Assert.All(await Task.WhenAll(readers), complete => Assert.True(complete > 0));
		Assert.Equal("pipe-499", BridgeConnectionFile.TryRead(_appName)!.PipeName);
		Assert.Equal([FilePath], Directory.GetFiles(Path.GetDirectoryName(FilePath)!));
	}

	[Fact]
	public async Task WriteWaitsForAProgramThatHoldsTheFileForAMoment()
	{
		BridgeConnectionFile.Write(_appName, Info("old"));
		var holder = new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.Read);
		var release = Task.Run(async () =>
		{
			await Task.Delay(60);
			await holder.DisposeAsync();
		});

		BridgeConnectionFile.Write(_appName, Info("new"));

		await release;
		Assert.Equal("new", BridgeConnectionFile.TryRead(_appName)!.PipeName);
	}

	[Fact]
	public void FailedWriteThrowsKeepsTheOldFileAndLeavesNoSecretBehind()
	{
		BridgeConnectionFile.Write(_appName, Info("old"));
		using (new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.Read))
			Assert.ThrowsAny<Exception>(() => BridgeConnectionFile.Write(_appName, Info("new")));

		Assert.Equal("old", BridgeConnectionFile.TryRead(_appName)!.PipeName);
		Assert.Equal([FilePath], Directory.GetFiles(Path.GetDirectoryName(FilePath)!));
	}

	[Fact]
	public void DeleteKeepsAFileItCannotRead()
	{
		BridgeConnectionFile.Write(_appName, Info("mine"));
		using (new FileStream(FilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
		{
			Assert.Null(BridgeConnectionFile.TryRead(_appName));
			BridgeConnectionFile.Delete(_appName, Info("mine"));
		}

		Assert.True(File.Exists(FilePath));
		BridgeConnectionFile.Delete(_appName, Info("other"));
		Assert.True(File.Exists(FilePath));
		BridgeConnectionFile.Delete(_appName, Info("mine"));
		Assert.False(File.Exists(FilePath));
	}
}
