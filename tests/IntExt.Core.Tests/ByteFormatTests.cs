using IntExt.Core;

namespace IntExt.Core.Tests;

public class ByteFormatTests
{
    [Theory]
    [InlineData(-1, "—")]
    [InlineData(0, "0 B")]
    [InlineData(1023, "1023 B")]
    [InlineData(1536, "1,5 KB")]
    [InlineData(20 * 1024, "20 KB")]
    [InlineData(5L * 1024 * 1024 * 1024, "5,0 GB")]
    public void Format(long bytes, string expected) => Assert.Equal(expected, ByteFormat.Format(bytes));
}
