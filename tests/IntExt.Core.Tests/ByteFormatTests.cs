using IntExt.Core;

namespace IntExt.Core.Tests;

public class ByteFormatTests
{
    [Theory]
    [InlineData(-1, "—")]
    [InlineData(0, "0 B")]
    [InlineData(999, "999 B")]
    [InlineData(1536, "1,5 KB")]
    [InlineData(20 * 1024, "20 KB")]
    [InlineData(999L * 1024 * 1024, "999 MB")]
    [InlineData(5L * 1024 * 1024 * 1024, "5,0 GB")]
    public void Format(long bytes, string expected) => Assert.Equal(expected, ByteFormat.Format(bytes));

    /// <summary>Nella 1.3.0 l'unità cambiava a 1024: usciva «1008 MB» accanto a «1,7 GB».</summary>
    [Theory]
    [InlineData(1000, "0,98 KB")]
    [InlineData(1023, "1,0 KB")]
    [InlineData(1024, "1,0 KB")]
    [InlineData(1023693, "0,98 MB")] // 999,7 KB: arrotondato sarebbe «1000 KB»
    [InlineData(1008L * 1024 * 1024, "0,98 GB")]
    [InlineData(1023L * 1024 * 1024, "1,0 GB")]
    [InlineData(1000L * 1024 * 1024 * 1024, "0,98 TB")]
    public void The_unit_changes_from_one_thousand_so_no_number_has_four_digits(long bytes, string expected) =>
        Assert.Equal(expected, ByteFormat.Format(bytes));
}
