using System.Text;

namespace DesktopMcp.Protocol;

public static class BoundedLineReader
{
	/// <summary>
	/// Reads one line without its line break, or returns <see langword="null"/> at the end of the stream.
	/// </summary>
	/// <param name="reader">The reader to read from.</param>
	/// <param name="maxLength">The most characters (not bytes) the line may have, not counting the line break.</param>
	/// <param name="cancellationToken">Stops the read.</param>
	/// <exception cref="InvalidDataException">The line is longer than <paramref name="maxLength"/> characters.</exception>
	public static async Task<string?> ReadLineAsync(TextReader reader, int maxLength, CancellationToken cancellationToken)
	{
		ArgumentNullException.ThrowIfNull(reader);
		ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxLength);

		// TextReader.ReadLineAsync has no limit, so the other side could make us hold any amount of text.
		var builder = new StringBuilder();
		var buffer = new char[1];
		var pendingCarriageReturn = false;
		while (true)
		{
			var read = await reader.ReadAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false);
			if (read == 0)
			{
				if (pendingCarriageReturn)
					builder.Append('\r');
				return builder.Length == 0 ? null : builder.ToString();
			}

			var character = buffer[0];
			if (character == '\n')
				return builder.ToString();

			// A '\r' is held back: it is part of the line break when '\n' follows, so it must not count against the limit.
			if (pendingCarriageReturn)
			{
				Append(builder, '\r', maxLength);
				pendingCarriageReturn = false;
			}

			if (character == '\r')
				pendingCarriageReturn = true;
			else
				Append(builder, character, maxLength);
		}
	}

	private static void Append(StringBuilder builder, char character, int maxLength)
	{
		if (builder.Length >= maxLength)
			throw new InvalidDataException($"The line is longer than {maxLength} characters.");

		builder.Append(character);
	}
}
