using System;
using System.Collections.Generic;
using System.Windows.Forms;
using Xunit;

namespace Radios.Tests
{
    /// <summary>
    /// Alt and F1 inside a layer (#778). A layer may take a NAMED set of Alt
    /// chords through <see cref="ValueSubLayerDefinition.AltKeys"/>; every
    /// other one is refused with the layer open, and Alt+F4 always reaches the
    /// window.
    /// </summary>
    [Collection(RadioConfigStaticsCollection.Name)]
    public sealed class ValueLayerShiftAltTests : IDisposable
    {
        private readonly RadioConfigStaticsScope _scope = new(nameof(ValueLayerShiftAltTests));
        public ValueLayerShiftAltTests() => Lexicon.Load(Lexicon.Partitions);
        public void Dispose() => _scope.Dispose();

        private static ValueSubLayer Open(Func<Keys, bool>? alt, List<Keys> host)
        {
            var def = new ValueSubLayerDefinition
            {
                Id = "noise",
                Selection = ValueLayerSelection.ByLetter,
                Targets = new List<ValueTarget> { new() { Id = "x", Read = () => 0, Apply = _ => { }, Number = _ => "" } },
                InitialTarget = -1,
                DescribeClosed = () => "closed",
                HostKeys = k => { host.Add(k); return false; },
                AltKeys = alt,
            };
            return ValueSubLayer.EnterForTest(def, (_, _) => { }, (_, _) => { }, _ => { }, () => VerbosityLevel.Terse);
        }

        private static readonly Keys[] Claimed =
        {
            Keys.A | Keys.Shift | Keys.Alt, Keys.F | Keys.Shift | Keys.Alt, Keys.R | Keys.Shift | Keys.Alt,
            Keys.OemCloseBrackets | Keys.Shift | Keys.Alt, Keys.OemOpenBrackets | Keys.Shift | Keys.Alt,
        };

        [Fact]
        public void The_named_Alt_chords_reach_the_layer_and_every_other_one_is_refused_with_the_layer_open()
        {
            // Noel, 2026-10-21 20:50: "yep, I'd drop alt and f1 as well". Before
            // it every other Alt chord went on to the menu bar and the app.
            var taken = new List<Keys>();
            var layer = Open(k => { if (Array.IndexOf(Claimed, k) < 0) return false; taken.Add(k); return true; }, new List<Keys>());
            foreach (var k in Claimed) Assert.Equal(ValueLayerKeyResult.Handled, layer.HandleKey(k));
            Assert.Equal(Claimed, taken);

            foreach (var k in new[] { Keys.A | Keys.Alt, Keys.F | Keys.Alt, Keys.R | Keys.Alt, Keys.OemCloseBrackets | Keys.Alt,
                                      Keys.T | Keys.Alt | Keys.Shift, Keys.Up | Keys.Alt | Keys.Shift,
                                      Keys.F | Keys.Alt | Keys.Control | Keys.Shift, Keys.F1, Keys.F1 | Keys.Control })
            {
                Assert.Equal(ValueLayerKeyResult.Handled, layer.HandleKey(k));
                Assert.True(layer.IsLive);
            }
            Assert.Equal(Claimed, taken);
        }

        [Fact]
        public void Alt_F4_is_the_windows_even_to_a_hook_that_would_take_anything()
        {
            var offered = new List<Keys>();
            var layer = Open(k => { offered.Add(k); return true; }, new List<Keys>());
            Assert.Equal(ValueLayerKeyResult.PassThrough, layer.HandleKey(Keys.F4 | Keys.Alt));
            Assert.Equal(ValueLayerKeyResult.PassThrough, layer.HandleKey(Keys.F4 | Keys.Alt | Keys.Shift));
            Assert.Empty(offered);
            Assert.True(layer.IsLive);
        }

        [Fact]
        public void A_layer_that_names_no_Alt_chords_refuses_them_all_and_never_asks_the_host()
        {
            var host = new List<Keys>();
            var layer = Open(null, host);
            foreach (var k in Claimed) Assert.Equal(ValueLayerKeyResult.Handled, layer.HandleKey(k));
            Assert.Empty(host);
            Assert.True(layer.IsLive);
        }

        [Fact]
        public void Alt_on_its_own_is_refused_when_the_window_asks_for_the_menu_bar()
        {
            var layer = Open(null, new List<Keys>());
            Assert.Equal(ValueLayerKeyResult.PassThrough, layer.HandleKey(Keys.Menu | Keys.Alt)); // the key-down: no answer yet
            layer.RefuseMenuBar();
            Assert.True(layer.IsLive);
        }
    }
}
