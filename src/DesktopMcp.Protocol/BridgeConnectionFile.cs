using System.Text.Json;
using System.Text.RegularExpressions;

namespace DesktopMcp.Protocol;

/// <summary>
/// The connection file under the user's local app data, <c>%LOCALAPPDATA%\DesktopMcp\&lt;appName&gt;\bridge.json</c>.
/// The app writes it when the bridge starts and deletes it when the bridge stops; the MCP server reads it.
/// It sits in the user's own profile, so other users cannot read the secret.
/// </summary>
public static partial class BridgeConnectionFile
{
	private const int MaxAttempts = 10;
	private static readonly TimeSpan _retryDelay = TimeSpan.FromMilliseconds(20);

	/// <summary>
	/// Checks that an app name is safe to use in a path and a pipe name.
	/// </summary>
	public static string ValidateAppName(string appName)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(appName);
		if (!AppNamePattern().IsMatch(appName))
			throw new ArgumentException("The app name may only contain letters, digits, '.', '-' and '_' (max 64).", nameof(appName));

		return appName;
	}

	public static string GetPath(string appName) => Path.Combine(
		Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
		"DesktopMcp", ValidateAppName(appName), "bridge.json");

	/// <summary>
	/// Writes a temporary file and moves it into place, so a reader never sees half a file (for a moment it can see none).
	/// </summary>
	/// <exception cref="IOException">The file could not be written, also not after a few tries.</exception>
	public static void Write(string appName, BridgeConnectionInfo info)
	{
		ArgumentNullException.ThrowIfNull(info);

		var path = GetPath(appName);
		Directory.CreateDirectory(Path.GetDirectoryName(path)!);
		var temporary = $"{path}.{Guid.NewGuid():N}.tmp";
		try
		{
			File.WriteAllText(temporary, JsonSerializer.Serialize(info));
			Retry(() =>
			{
				// Not "Move with overwrite": Windows refuses to replace a file that a reader has open, but it allows deleting one that is opened with full sharing.
				File.Delete(path);
				File.Move(temporary, path);
			});
		}
		finally
		{
			// Gone after a successful move; after a failed one it must not stay behind, because it holds the secret.
			File.Delete(temporary);
		}
	}

	public static BridgeConnectionInfo? TryRead(string appName)
	{
		var path = GetPath(appName);
		if (!File.Exists(path))
			return null;

		try
		{
			// Full sharing, so that a reader never stops the app from replacing or deleting its file.
			using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
			return JsonSerializer.Deserialize<BridgeConnectionInfo>(stream);
		}
		catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
		{
			return null;
		}
	}

	/// <summary>
	/// Deletes the file, but only when it surely belongs to <paramref name="owner"/>: a second instance of the app may have replaced it with its own.
	/// A file that cannot be read stays; the MCP server treats it as "not running", and the next start replaces it.
	/// </summary>
	public static void Delete(string appName, BridgeConnectionInfo owner)
	{
		ArgumentNullException.ThrowIfNull(owner);

		// The pipe name is random per start, so it tells the instances apart.
		if (TryRead(appName)?.PipeName == owner.PipeName)
			Retry(() => File.Delete(GetPath(appName)));
	}

	/// <summary>
	/// Another program (an MCP server, a virus scanner) can hold the file for a moment. Waits at most about 0.2 seconds, because the app calls this on its UI thread.
	/// </summary>
	private static void Retry(Action action)
	{
		for (var attempt = 1; ; attempt++)
		{
			try
			{
				action();
				return;
			}
			catch (Exception ex) when (attempt < MaxAttempts && ex is IOException or UnauthorizedAccessException)
			{
				Thread.Sleep(_retryDelay);
			}
		}
	}

	[GeneratedRegex("^[A-Za-z0-9._-]{1,64}$")]
	private static partial Regex AppNamePattern();
}
