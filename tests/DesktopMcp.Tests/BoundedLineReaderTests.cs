using DesktopMcp.Protocol;

namespace DesktopMcp.Tests;

public class BoundedLineReaderTests
{
	[Theory]
	[InlineData("abc\nrest", "abc")]
	[InlineData("abc\r\nrest", "abc")]
	[InlineData("abc", "abc")]
	[InlineData("a\rb\n", "a\rb")]
	public async Task ReadsOneLine(string text, string expected)
	{
		var line = await BoundedLineReader.ReadLineAsync(new StringReader(text), 10, default);

		Assert.Equal(expected, line);
	}

	[Fact]
	public async Task ReturnsNullAtTheEnd()
	{
		Assert.Null(await BoundedLineReader.ReadLineAsync(new StringReader(""), 10, default));
	}

	[Theory]
	[InlineData("\n")]
	[InlineData("\r\n")]
	public async Task AcceptsALineOfExactlyTheLimit(string lineBreak)
	{
		var line = await BoundedLineReader.ReadLineAsync(new StringReader(new string('x', 10) + lineBreak), 10, default);

		Assert.Equal(new string('x', 10), line);
	}

	[Theory]
	[InlineData("\n")]
	[InlineData("\r\n")]
	[InlineData("")]
	public async Task ThrowsWhenTheLineIsTooLong(string lineBreak)
	{
		await Assert.ThrowsAsync<InvalidDataException>(() =>
			BoundedLineReader.ReadLineAsync(new StringReader(new string('x', 11) + lineBreak), 10, default));
	}
}
