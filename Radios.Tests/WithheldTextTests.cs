using JJTrace;
using Xunit;

namespace Radios.Tests
{
    /// <summary>
    /// #768: a sentence that may be said on this computer and not shared, as it
    /// is written into the diagnostic log and the output transcript. Every
    /// sentence here is this file's own, because what is withheld stays withheld
    /// for the life of the process.
    /// </summary>
    public class WithheldTextTests
    {
        private static void Withhold(string spoken, string upTo) =>
            WithheldText.Withhold(spoken, spoken.IndexOf(upTo, System.StringComparison.Ordinal), spoken.Substring(0, spoken.IndexOf(upTo, System.StringComparison.Ordinal)) + "(left out)");

        [Fact]
        public void A_line_is_changed_only_where_it_quotes_the_withheld_part()
        {
            const string said = "Withheld one keeps up. It used 73 percent of the time, and 9.1 at most.";
            Assert.Equal("before '" + said + "' after", WithheldText.Shared("before '" + said + "' after"));   // nothing withheld yet
            Withhold(said, "73");
            Assert.Equal("before 'Withheld one keeps up. It used (left out)' after", WithheldText.Shared("before '" + said + "' after"));
            // Twice in one line, and quoted only in part, which still gives the first figure.
            Assert.Equal("Withheld one keeps up. It used (left out) and Withheld one keeps up. It used (left out)…",
                WithheldText.Shared(said + " and " + said.Substring(0, 34) + "…"));
            // Quoted to before the figure: as it was.
            Assert.Equal("Withheld one keeps up. It used …", WithheldText.Shared("Withheld one keeps up. It used …"));
            Assert.Equal("Another keeps up. It used 73 percent of the time.", WithheldText.Shared("Another keeps up. It used 73 percent of the time."));
            Assert.Null(WithheldText.Shared(null));
            Assert.Equal("", WithheldText.Shared(""));
        }

        /// <summary>Two runs say nearly the same sentence. The one a line quotes furthest is the one it is quoting, so nothing of the other's figure is left behind.</summary>
        [Fact]
        public void Of_two_that_begin_alike_the_one_being_quoted_is_the_one_replaced()
        {
            const string first = "Withheld two keeps up. It used 41 percent, 5.2 at most.";
            const string second = "Withheld two keeps up. It used 47 percent, 6.8 at most.";
            Withhold(first, "41");
            Withhold(second, "47");
            Assert.Equal("Withheld two keeps up. It used (left out)", WithheldText.Shared(first));
            Assert.Equal("Withheld two keeps up. It used (left out)", WithheldText.Shared(second));
            Assert.Equal("Withheld two keeps up. It used (left out)", WithheldText.Shared(second.Substring(0, 40)));
        }
    }
}
