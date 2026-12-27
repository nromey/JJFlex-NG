using System;
using Radios.Speech;
using Xunit;

namespace Radios.Tests
{
    /// <summary>
    /// At Chatty the key pressed is named in front of what it did (#778).
    /// </summary>
    [Collection(RadioConfigStaticsCollection.Name)]
    public sealed class PressedKeyNameTests : IDisposable
    {
        private readonly RadioConfigStaticsScope _scope = new(nameof(PressedKeyNameTests));
        private readonly VerbosityLevel _before = ScreenReaderOutput.CurrentVerbosity;
        private readonly bool _setting = AccessibilityConfig.Current.SpeakPressedKeys;
        private long _now = 100_000;
        private Action? _alone;

        public PressedKeyNameTests()
        {
            Lexicon.Load(Lexicon.Partitions);
            PressedKeyName.ResetForTest();
            PressedKeyName.InUse = true;
            PressedKeyName.Clock = () => _now;
            PressedKeyName.After = (_, action) => _alone = action;
            AccessibilityConfig.Current.SpeakPressedKeys = true;
            ScreenReaderOutput.CurrentVerbosity = VerbosityLevel.Chatty;
        }

        public void Dispose()
        {
            PressedKeyName.ResetForTest();
            AccessibilityConfig.Current.SpeakPressedKeys = _setting;
            ScreenReaderOutput.CurrentVerbosity = _before;
            _scope.Dispose();
        }

        [Fact]
        public void The_name_and_the_result_are_one_sentence_and_the_next_one_is_plain()
        {
            PressedKeyName.Press("Ctrl+N");
            Assert.Equal("Ctrl+N, NNR on", PressedKeyName.Lead("NNR on"));
            Assert.Equal("Something later", PressedKeyName.Lead("Something later"));
        }

        [Fact]
        public void Below_Chatty_or_with_the_setting_off_or_outside_the_app_nothing_is_named()
        {
            ScreenReaderOutput.CurrentVerbosity = VerbosityLevel.Terse;
            PressedKeyName.Press("A");
            Assert.Equal("x", PressedKeyName.Lead("x"));

            ScreenReaderOutput.CurrentVerbosity = VerbosityLevel.Chatty;
            AccessibilityConfig.Current.SpeakPressedKeys = false;
            PressedKeyName.Press("B");
            Assert.Equal("x", PressedKeyName.Lead("x"));

            AccessibilityConfig.Current.SpeakPressedKeys = true;
            PressedKeyName.InUse = false;
            PressedKeyName.Press("C");
            Assert.Equal("x", PressedKeyName.Lead("x"));
        }

        [Fact]
        public void A_held_key_is_named_once_and_a_fresh_press_after_a_pause_again()
        {
            // JAWS sends a hold as presses about 250 ms apart, so that is the case.
            PressedKeyName.Press("Up");
            Assert.Equal("Up, 5", PressedKeyName.Lead("5"));
            for (int i = 6; i < 20; i++)
            {
                _now += 250;
                PressedKeyName.Press("Up");
                Assert.Equal(i.ToString(), PressedKeyName.Lead(i.ToString()));
            }
            _now += PressedKeyName.HeldMs + 1;
            PressedKeyName.Press("Up");
            Assert.Equal("Up, 20", PressedKeyName.Lead("20"));
            PressedKeyName.Press("Down");
            Assert.Equal("Down, 19", PressedKeyName.Lead("19"));
        }

        [Fact]
        public void A_key_that_says_nothing_has_its_name_said_alone()
        {
            PressedKeyName.Press("F7");
            _alone!();                                             // said by itself, and so not again
            Assert.Equal("x", PressedKeyName.Lead("x"));

            PressedKeyName.Press("F8");
            var late = _alone;
            PressedKeyName.Press("F9");
            late!();                                               // F8's turn comes after F9 was pressed: too late
            Assert.Equal("F9, x", PressedKeyName.Lead("x"));
        }

        [Fact]
        public void A_key_nobody_here_took_or_one_that_says_its_own_name_adds_nothing()
        {
            PressedKeyName.Press("Tab");
            PressedKeyName.NotAPress();
            Assert.Equal("x", PressedKeyName.Lead("x"));

            PressedKeyName.Press("F7");
            PressedKeyName.Press(null);                            // the JJ key, straight after
            Assert.Equal("JJ", PressedKeyName.Lead("JJ"));
        }

        [Fact]
        public void The_choice_is_on_until_turned_off_and_survives_a_save()
        {
            Assert.True(new AccessibilityConfig().SpeakPressedKeys);
            string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "jjf-pressedkeys-" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(dir);
            try
            {
                var c = new AccessibilityConfig { SpeakPressedKeys = false };
                var s = new System.Xml.Serialization.XmlSerializer(typeof(AccessibilityConfig));
                string f = System.IO.Path.Combine(dir, "a.xml");
                using (var w = System.IO.File.Create(f)) s.Serialize(w, c);
                using var r = System.IO.File.OpenRead(f);
                Assert.False(((AccessibilityConfig)s.Deserialize(r)!).SpeakPressedKeys);
            }
            finally { System.IO.Directory.Delete(dir, true); }
        }
    }
}
