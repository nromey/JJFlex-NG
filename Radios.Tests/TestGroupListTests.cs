using JJFlex.TestGroups;
using Xunit;

namespace Radios.Tests
{
    /// <summary>
    /// No test class can drop out of the side-by-side run unseen: each is in
    /// exactly one group of <c>test-groups.txt</c>, and every listed class exists.
    /// </summary>
    public class TestGroupListTests
    {
        private const string List = "# a note\ngroup speech | beside | 10 | what is said\ngroup keys | beside | 5 | the keys\n"
                                    + "A.SpeechTests : speech\nA.KeyTests : keys\n";

        [Fact]
        public void Every_test_class_is_in_exactly_one_group()
        {
            var classes = TestGroupList.TestClassesIn(typeof(TestGroupListTests).Assembly);
            Assert.Contains(typeof(TestGroupListTests).FullName, classes);
            Assert.Empty(TestGroupList.Problems("Radios.Tests", TestGroupList.Read("Radios.Tests"), classes));
        }

        [Fact]
        public void A_list_that_matches_has_no_problems() =>
            Assert.Empty(TestGroupList.Problems("Radios.Tests", List, ["A.SpeechTests", "A.KeyTests"]));

        [Fact]
        public void A_class_in_no_group_is_named() =>
            Assert.Equal(["A.NewTests is in no group. Give it a line in test-groups.txt."],
                TestGroupList.Problems("Radios.Tests", List, ["A.SpeechTests", "A.KeyTests", "A.NewTests"]));

        [Fact]
        public void A_class_in_two_groups_is_named() =>
            Assert.Equal(["A.KeyTests is listed twice, in keys and in speech."],
                TestGroupList.Problems("Radios.Tests", List + "A.KeyTests : speech\n", ["A.SpeechTests", "A.KeyTests"]));

        [Fact]
        public void A_listed_class_that_is_gone_is_named() =>
            Assert.Equal(["A.KeyTests is listed, but there is no such test class."],
                TestGroupList.Problems("Radios.Tests", List, ["A.SpeechTests"]));

        [Theory]
        [InlineData("JJFlexWpf.Tests", "group speech | never", "The group speech is never: only JJFlexWpf.Tests has a group needs-a-window, and only that group is never run.")]
        [InlineData("JJFlexWpf.Tests", "group needs-a-window | beside", "The group needs-a-window is beside: only JJFlexWpf.Tests has a group needs-a-window, and only that group is never run.")]
        [InlineData("Radios.Tests", "group needs-a-window | never", "The group needs-a-window is never: only JJFlexWpf.Tests has a group needs-a-window, and only that group is never run.")]
        [InlineData("JJFlexWpf.Tests", "group speech | later", "The group speech is not beside, alone or never.")]
        [InlineData("JJFlexWpf.Tests", "group needs-a-window | never", null)]
        public void Only_the_group_that_needs_a_window_is_never_run(string project, string group, string? problem) =>
            Assert.Equal(problem is null ? [] : [problem], TestGroupList.Problems(project, group + " | 1 | about\n", []));

        [Fact]
        public void A_class_in_a_group_the_file_does_not_have_is_named() =>
            Assert.Equal(["A.NewTests is in \"tuning\", which is not a group in this file."],
                TestGroupList.Problems("Radios.Tests", List + "A.NewTests : tuning\n", ["A.SpeechTests", "A.KeyTests", "A.NewTests"]));

        /// <summary>
        /// What the run holds its results to is told apart by name: a row that did not run is named, also when
        /// another ran in its place. The checks are the command's own self-test; no tests are run. Needs Python on PATH.
        /// </summary>
        [Fact]
        public void The_run_command_names_a_row_that_did_not_run()
        {
            string script = System.IO.Path.Combine(FlexBasePartials.RepoRoot(), "tools", "run-tests", "test_names.py");
            var start = new System.Diagnostics.ProcessStartInfo(ChangelogSealScriptTests.Interpreter())
            { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
            start.ArgumentList.Add("-I");
            start.ArgumentList.Add(script);
            var (exit, output, errors, timedOut) = ChangelogSealScriptTests.RunBounded(start, 60_000);
            Assert.False(timedOut, "the self-test did not finish in a minute");
            Assert.True(exit == 0 && output.Trim() == "all passed", output + errors);
        }
    }
}
