using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows.Forms;
using JJTrace;

namespace Radios
{
    /// <summary>
    /// The arrow pair a SINGLE-value layer adjusts with: left/right for a
    /// spatial value, up/down for a magnitude. The single-value façade of
    /// <see cref="ValueSubLayerDefinition"/> uses this; multi-target layers
    /// declare <see cref="ValueLayerAxes"/> per target instead.
    /// </summary>
    public enum ValueLayerAxis
    {
        LeftRight,
        UpDown,
    }

    /// <summary>
    /// Which arrow pairs adjust one target. A target that accepts both is
    /// the audio layer's pan — Up/Down adjusts everything in that layer, and
    /// Left/Right ALSO adjusts pan because for that one target direction
    /// means something real (#514). The other pair is never silently dead:
    /// it speaks the target's wrong-axis hint.
    /// </summary>
    [Flags]
    public enum ValueLayerAxes
    {
        None = 0,
        LeftRight = 1,
        UpDown = 2,
        Both = LeftRight | UpDown,
    }

    /// <summary>
    /// Which physical Shift key is down. <c>System.Windows.Forms.Keys</c>
    /// carries one Shift bit and no side; the filter layer (#516) needs the
    /// side — Left Shift grabs the low edge, Right Shift the high edge — so
    /// the host supplies a probe (<see cref="ValueSubLayerDefinition.ShiftSideNow"/>)
    /// that the engine asks at the instant of the press.
    /// </summary>
    public enum ShiftSide
    {
        None,
        Left,
        Right,
        Both,
    }

    /// <summary>
    /// How a layer decides WHICH target a press adjusts. One layer, one
    /// policy; the policy is the whole difference between the consumers.
    /// </summary>
    public enum ValueLayerSelection
    {
        /// <summary>
        /// One value; the definition's own Read/Apply/Axis fields describe it.
        /// Pan was this before it joined the audio layer; #187's transmit
        /// power is this.
        /// </summary>
        Single,

        /// <summary>
        /// Letters pick the target (<see cref="ValueTarget.SelectKey"/>);
        /// Up/Down adjusts the picked one, and Left/Right adjusts it too when
        /// it declares that axis. The audio layer (#514).
        /// </summary>
        ByLetter,

        /// <summary>
        /// Left/Right step through the targets in order and Up/Down adjust —
        /// the TWO-AXIS form Noel described for the equalisers on 2026-09-01:
        /// "right and left arrow would go from setting to setting". A target
        /// is always selected; the first one at entry.
        /// </summary>
        ByLeftRight,

        /// <summary>
        /// Nothing stays selected. Each press names its own target by the
        /// modifier held at that instant — which Shift, whether Ctrl — and
        /// the key itself is the verb. The filter layer (#516): Left Shift
        /// means the low edge, Right Shift the high edge, no modifier the
        /// whole filter.
        /// </summary>
        ByModifier,
    }

    /// <summary>
    /// Where a jump key PLACES a value, rather than hunting for it with the
    /// arrows (#522). Home is the minimum, End the maximum, 0 the centre —
    /// and on a target with no centre declared, zero. The same three keys on
    /// every target in every layer: <c>Home</c> and <c>End</c> already mean
    /// minimum and maximum on every range control in Windows, including
    /// every slider in this app, so spending them on a bespoke meaning
    /// inside one layer would charge the operator for knowledge they
    /// already have.
    /// </summary>
    public enum ValueLayerJump
    {
        /// <summary>Hard left: <see cref="ValueTarget.Min"/>, or whatever
        /// <see cref="ValueTarget.Constrain"/> allows below it.</summary>
        Minimum,

        /// <summary>Hard right: <see cref="ValueTarget.Max"/>, constrained.</summary>
        Maximum,

        /// <summary>The value the operator returns to:
        /// <see cref="ValueTarget.Anchor"/>, or zero where none is declared.</summary>
        Centre,
    }

    /// <summary>Why a layer closed — for the host's exit hook.</summary>
    public enum ValueLayerExit
    {
        Confirmed,
        Cancelled,
        Dropped,
    }

    /// <summary>
    /// Why a key the layer did not take was REFUSED and kept inside rather
    /// than let out (#778). Passed to <see cref="ValueSubLayerDefinition.DescribeUnknownKey"/>
    /// so the host can choose the recovery sentence without re-deriving the
    /// classification; the engine owns the decision, the host owns the words.
    /// </summary>
    public enum ValueLayerRefusal
    {
        /// <summary>
        /// Any key this layer does not bind that is not a digit and that the
        /// host does not name as acting in place: Noel's Z, a real hotkey
        /// such as Ctrl+F, Tab. Since #778b the only ways out of a layer are
        /// Enter, Escape and the JJ key (Noel, 2026-10-19 14:35), so such a key
        /// is refused and the layer stays. The name predates that ruling, when
        /// only keys with nowhere to go were kept; the meaning is now "not a key
        /// in this layer".
        /// </summary>
        NowhereToGo,

        /// <summary>
        /// The key is one that STARTS TYPED ENTRY on the main window — a bare
        /// digit on either row. Forwarded, it begins frequency entry on the
        /// frequency field, jumps a slice on the pan field, or begins number
        /// entry on a value box; "4, 0, 0, Enter" meant as a 400 millisecond
        /// VOX delay is 400 kilohertz. Refused like any other key the layer
        /// does not take, and kept separate only so the operator hears a
        /// sentence about numbers rather than the generic one.
        /// </summary>
        TypedEntry,
    }

    /// <summary>
    /// What <see cref="ValueSubLayer.HandleKey"/> did with a key, so the host
    /// dispatcher knows whether to consume it, let it travel, or re-arm the
    /// leader. The host owns the plumbing; the layer owns the decision.
    /// </summary>
    public enum ValueLayerKeyResult
    {
        /// <summary>Consumed; the layer is still live.</summary>
        Handled,

        /// <summary>
        /// Not consumed and the layer is STILL LIVE. Alt+F4 and the keys the
        /// host names as acting in place (the verbosity cycle, push to talk,
        /// the transmit lock) travel on so the app keeps working under the
        /// layer — the volume-mode precedent.
        /// </summary>
        PassThrough,

        /// <summary>Consumed; the layer closed (Enter confirm or Escape cancel).</summary>
        Closed,

        /// <summary>
        /// The layer confirmed and closed, and the key was NOT consumed: it
        /// keeps the value and travels on to mean what it always means.
        /// From #778b (the only ways out are Enter, Escape and the JJ key;
        /// Noel, 2026-10-19 14:35) until 2026-12-20 the engine never returned
        /// it. Since Noel's ruling of 2026-12-20 21:53 it is returned for one
        /// thing only: a key the host names in
        /// <see cref="ValueSubLayerDefinition.ConfirmThenActKeys"/>, which is
        /// the tuning layer's Ctrl+F (the frequency box).
        /// </summary>
        ClosedPassThrough,

        /// <summary>
        /// Ctrl+J inside the layer: confirmed and closed silently; the host
        /// should arm a fresh leader chord.
        /// </summary>
        ClosedHandOff,
    }

    /// <summary>
    /// Earcon hooks. The engine lives below JJFlexWpf, where EarconPlayer
    /// lives, so the host wires these at Enter time. All optional; speech is
    /// the engine's own and does not route through here.
    /// </summary>
    public sealed class ValueLayerCues
    {
        /// <summary>Layer opened (LeaderEnterTone at the keyboard host).</summary>
        public Action? Entered;

        /// <summary>Layer closed by any spoken path (LeaderCancelTone).</summary>
        public Action? Closed;

        /// <summary>A key was refused but the layer stays (LeaderInvalidTone).</summary>
        public Action? Invalid;

        /// <summary>
        /// Whether the cues above will actually be HEARD right now — false
        /// when the operator has switched earcons off, as a whole or for the
        /// category these tones belong to. Null means yes.
        ///
        /// Read when a key is refused (#528): below Chatty the
        /// <see cref="Invalid"/> tone is the whole answer and the hint stays
        /// unspoken, so if the tone cannot sound the hint is spoken instead.
        /// A refusal is never silent. The engine cannot read the earcon
        /// switches itself — they live in the host above it — so the host
        /// says. See <see cref="Speech.RefusalVoice"/> for the rule.
        /// </summary>
        public Func<bool>? Audible;

        /// <summary>The in-layer help spoke or opened (LeaderHelpTone).</summary>
        public Action? Help;

        /// <summary>
        /// A nudge could not move the target — the rail. Optional; a layer
        /// whose rails are audible by number alone leaves it null.
        /// </summary>
        public Action? Rail;
    }

    /// <summary>
    /// One adjustable thing inside a layer: how to read and write it, its
    /// range and steps, which keys reach it, and its spoken forms. A layer
    /// is a list of these plus a <see cref="ValueLayerSelection"/> policy.
    /// </summary>
    public sealed class ValueTarget
    {
        /// <summary>Short stable id ("pan", "low-edge"). Part of the speech
        /// subject and the trace tag. Not spoken.</summary>
        public string Id = "";

        /// <summary>The spoken name, for selection announcements and hints
        /// when no <see cref="DescribeSelected"/> is given ("Headphone").</summary>
        public string Name = "";

        /// <summary>
        /// The exact chord that selects this target in a
        /// <see cref="ValueLayerSelection.ByLetter"/> layer — a plain letter,
        /// or Ctrl+letter where the plain letter is already spoken for
        /// (headphone is Ctrl+H because plain H is help, #514). Keys.None for
        /// layers that select another way.
        /// </summary>
        public Keys SelectKey = Keys.None;

        /// <summary>
        /// The exact chord that FLIPS this target rather than picking it —
        /// the Ctrl tier of the four-tier grammar (#515): a plain letter
        /// picks a level, Ctrl+letter toggles a switch. A toggle holds
        /// <see cref="Min"/> (off) or <see cref="Max"/> (on), is never the
        /// current target — the pick is untouched and the arrows still move
        /// what was picked — and joins the touched list like any other
        /// target, so Escape puts it back and the restore sentence names it
        /// (#524: slice mute, PC audio, binaural). Keys.None for a target
        /// that is adjusted rather than switched.
        /// </summary>
        public Keys ToggleKey = Keys.None;

        /// <summary>Reached by <see cref="ToggleKey"/>, never picked and nudged.</summary>
        public bool IsToggle => ToggleKey != Keys.None;

        /// <summary>Reads the live value, to seed the shadow when the target is
        /// first reached — and before every step when <see cref="Linked"/>.</summary>
        public Func<int>? Read;

        /// <summary>
        /// Writes a value. Called on every nudge that moves, and on cancel's
        /// restore — never on confirm. Any safety gate belongs inside this
        /// delegate, where it guards nudges and restore alike.
        /// </summary>
        public Action<int>? Apply;

        /// <summary>
        /// Optional. When set, a nudge or a jump writes through this INSTEAD of
        /// <see cref="Apply"/>, and the engine does not speak the move itself:
        /// the host calls the second argument with the sentence once the write
        /// has really happened. For a value whose write the radio side may
        /// refuse or clamp, so the words come from what it became rather than
        /// from what was asked (#747, round six of the 2026-11-06 junk box:
        /// the receive filter, which FlexLib refuses in FM and clamps in other
        /// modes). <see cref="Apply"/> is still required: cancel's restore
        /// uses it. The second argument may be called from another thread; it
        /// only speaks.
        /// </summary>
        public Action<int, Action<string>>? ApplyThenSay;

        public int Min;
        public int Max = 100;

        /// <summary>Plain-arrow step.</summary>
        public int Step = 5;

        /// <summary>
        /// The step evaluated at each press, when it depends on state
        /// (the receive filter steps by its current width). Null = <see cref="Step"/>.
        /// </summary>
        public Func<int>? StepNow;

        /// <summary>Shift-arrow step. Plain is coarse, modified is fine — the
        /// same one-sentence rule Modern tuning uses. Unreachable in a
        /// <see cref="ValueLayerSelection.ByModifier"/> layer, where Shift is
        /// the selector; those layers step explicitly, on purpose (#516).</summary>
        public int FineStep = 1;

        /// <summary>
        /// A number typed in the layer sets this target (#778): its value is an
        /// amount, on the scale it is spoken in. False, the default, for a
        /// choice, a switch, or a thing with more than one number.
        /// </summary>
        public bool TakesTypedNumber;

        /// <summary>The steps the radio itself holds this value in (VOX delay's 20 milliseconds): a typed number goes to the nearest.</summary>
        public int TypedGrain = 1;

        /// <summary>Which arrow pairs adjust this target.</summary>
        public ValueLayerAxes Axes = ValueLayerAxes.UpDown;

        /// <summary>
        /// <see cref="ValueLayerSelection.ByModifier"/> only: the Shift key
        /// that addresses this target. Left for a low edge, Right for a high
        /// edge, None for the whole.
        /// </summary>
        public ShiftSide Shift = ShiftSide.None;

        /// <summary>
        /// <see cref="ValueLayerSelection.ByModifier"/> only: Ctrl addresses
        /// this target (width, about the centre).
        /// </summary>
        public bool Ctrl;

        /// <summary>
        /// This target is a VIEW over state the host holds — one of several
        /// coordinates on a compound value, like the edges, position and
        /// width of one filter. The engine re-reads it before every step, so
        /// moving one coordinate cannot leave another's shadow stale. The
        /// host's Read must return the host's own shadow and never a radio
        /// read-back, which is exactly what the engine's honesty rule
        /// forbids; and a layer with any linked target must supply
        /// <see cref="ValueSubLayerDefinition.Snapshot"/>, because restoring
        /// coordinates one at a time is nonsense.
        /// </summary>
        public bool Linked;

        /// <summary>
        /// The rail, when <see cref="Min"/> and <see cref="Max"/> cannot
        /// express it — a transmit edge is constrained against the OTHER
        /// edge. Runs after the clamp; returns the value that may actually be
        /// applied. A step that comes back unchanged is a rail hit and speaks
        /// <see cref="DescribeRail"/>.
        /// </summary>
        public Func<int, int>? Constrain;

        /// <summary>
        /// The value the operator returns to (pan: centre). <c>0</c> jumps
        /// here, plus any <see cref="AnchorKeys"/>. Null = zero, which is the
        /// centre of an unsigned target anyway (#522). Home and End need no
        /// declaration: they are <see cref="Min"/> and <see cref="Max"/>.
        /// </summary>
        public int? Anchor;

        /// <summary>Extra bare keys that jump to the anchor, beside <c>0</c>.</summary>
        public Keys[] AnchorKeys = Array.Empty<Keys>();

        /// <summary>The words form — interpretable, appended AFTER the number
        /// at Chatty ("Pan 32, left"), never instead of it (#536). Null = the
        /// number alone at every verbosity.</summary>
        public Func<int, string>? Words;

        /// <summary>The number form — precise and repeatable, spoken at every
        /// verbosity.</summary>
        public Func<int, string>? Number;

        /// <summary>
        /// The sentence spoken when this target is selected or asked about:
        /// (value) → "On-radio headphone 40". Null = the name and the
        /// verbosity-chosen form.
        /// </summary>
        public Func<int, string>? DescribeSelected;

        /// <summary>
        /// Spoken instead of the form when a step could not move the target:
        /// (value) → "Low edge 2650, at the limit". Null = the form repeats,
        /// which the coalescer states once and then drops (the settled rail
        /// behaviour). Without sight, a control that silently refuses to move
        /// is indistinguishable from a broken one (#516).
        /// </summary>
        public Func<int, string>? DescribeRail;

        /// <summary>A suffix appended to the selection sentence, evaluated at
        /// the time (", compander is off"). Null = nothing.</summary>
        public Func<string>? Note;

        /// <summary>Spoken when the wrong arrow pair is pressed on this
        /// target. Null = the definition's hint.</summary>
        public Func<string>? WrongAxisHint;

        /// <summary>
        /// Group this target belongs to, for layers with
        /// <see cref="ValueSubLayerDefinition.GroupKeys"/> (the filter
        /// layer's receive and transmit sides). Only the active group's
        /// targets answer a press. Null = every group.
        /// </summary>
        public string? Group;

        /// <summary>
        /// Bound to the active slice. Purely descriptive to the engine; the
        /// host re-binds these after a slice jump with
        /// <see cref="ValueSubLayer.Rebind"/>, and the inventory says so.
        /// </summary>
        public bool PerSlice;
    }

    /// <summary>One target put back by cancel, and to what.</summary>
    public readonly record struct ValueTargetRestore(ValueTarget Target, int RestoredTo);

    /// <summary>
    /// Everything a layer contributes to the engine: its targets (or, for a
    /// single value, that value), how targets are chosen, its sentences and
    /// its host hooks. The ENGINE owns everything the pattern settles once —
    /// see <see cref="ValueSubLayer"/> — and a definition deliberately cannot
    /// override any of it.
    /// </summary>
    public sealed class ValueSubLayerDefinition
    {
        /// <summary>
        /// Short stable id ("audio", "filter", "pan"). Becomes the speech
        /// subject and the trace tag. Not spoken.
        /// </summary>
        public string Id = "";

        /// <summary>How targets are chosen. Default Single.</summary>
        public ValueLayerSelection Selection = ValueLayerSelection.Single;

        /// <summary>The targets of a multi-target layer, in presentation order.</summary>
        public List<ValueTarget> Targets = new List<ValueTarget>();

        /// <summary>
        /// Index of the target selected at entry: ByLeftRight defaults to 0
        /// (a target is always selected), ByLetter to -1 (none until a letter
        /// is pressed) unless the door pre-selects one — Ctrl+J, Alt+P opens
        /// the audio layer on pan.
        /// </summary>
        public int InitialTarget = -1;

        // ── Single-value façade. Used when Selection is Single and Targets
        //    is empty: the engine builds one target from these. ──

        /// <summary>Reads the live value once, at entry, to seed the shadow.</summary>
        public Func<int>? Read;

        /// <summary>
        /// Writes a value to the radio. Called on every nudge and on cancel's
        /// restore — never on confirm, which keeps what is already applied and
        /// writes nothing. Any safety gate (#187's load-state rule) belongs
        /// inside this delegate, where it guards nudges and restore alike.
        /// </summary>
        public Action<int>? Apply;

        public int Min;
        public int Max = 100;

        /// <summary>Plain-arrow step.</summary>
        public int Step = 5;

        /// <summary>Shift-arrow step.</summary>
        public int FineStep = 1;

        /// <summary>Which arrow pair adjusts the single value.</summary>
        public ValueLayerAxis Axis = ValueLayerAxis.UpDown;

        /// <summary>The single value's anchor, which <c>0</c> jumps to. Null
        /// = zero (#522).</summary>
        public int? Anchor;

        /// <summary>Extra bare keys that jump to the anchor, beside <c>0</c>.</summary>
        public Keys[] AnchorKeys = Array.Empty<Keys>();

        /// <summary>The single value's words form, appended after the number
        /// at Chatty (#536).</summary>
        public Func<int, string>? Words;

        /// <summary>The single value's number form, spoken at every
        /// verbosity.</summary>
        public Func<int, string>? Number;

        /// <summary>Single value: spoken once on entry, (current, entry) → sentence.</summary>
        public Func<int, int, string>? DescribeEntry;

        /// <summary>Single value: the in-layer help, (current, entry) → sentence.</summary>
        public Func<int, int, string>? DescribeHelp;

        /// <summary>
        /// Single value: cancel's sentence, (restored value) → what came back
        /// and that the layer closed. Null falls back to <see cref="DescribeClosed"/>.
        /// </summary>
        public Func<int, string>? DescribeRestored;

        // ── Sentences every layer needs ──

        /// <summary>The closed marker ("Audio layer closed"). Required.</summary>
        public Func<string>? DescribeClosed;

        /// <summary>Spoken when the wrong arrow pair is pressed and the target
        /// has no hint of its own.</summary>
        public Func<string>? WrongAxisHint;

        // ── Multi-target sentences. Each receives the live layer so the host
        //    can read the current target, its value and its entry value. ──

        /// <summary>Multi-target: spoken once on entry.</summary>
        public Func<ValueSubLayer, string>? DescribeLayerEntry;

        /// <summary>Multi-target: the in-layer help, spoken when no navigable
        /// surface is available. Say the count first (#519).</summary>
        public Func<ValueSubLayer, string>? DescribeLayerHelp;

        /// <summary>
        /// Multi-target: cancel's sentence, given what was put back (possibly
        /// nothing). Null falls back to <see cref="DescribeClosed"/>.
        /// </summary>
        public Func<ValueSubLayer, IReadOnlyList<ValueTargetRestore>, string>? DescribeLayerRestored;

        /// <summary>ByLetter: spoken when an arrow is pressed before any
        /// target is picked.</summary>
        public Func<string>? PickTargetHint;

        /// <summary>
        /// ByModifier: spoken when the Shift bit arrived but no single side
        /// could be read — both Shifts down, or a Shift that a screen reader
        /// released between its synthesised pairs. The engine REFUSES rather
        /// than guessing an edge: moving the wrong edge silently is the
        /// failure this hint exists to make audible.
        /// </summary>
        public Func<string>? WhichShiftHint;

        /// <summary>ByModifier: spoken when the modifier and key name no
        /// target (Left Shift with Up). Null = <see cref="WrongAxisHint"/>.</summary>
        public Func<string>? NoVerbHint;

        // ── Groups (the filter layer's receive and transmit sides) ──

        /// <summary>Exact chord → group id. T for transmit, R for receive.</summary>
        public Dictionary<Keys, string> GroupKeys = new Dictionary<Keys, string>();

        /// <summary>The group active at entry. The filter layer lands on receive (#516).</summary>
        public string? InitialGroup;

        /// <summary>Spoken when a group is switched to, or re-asked for: (group) → sentence.</summary>
        public Func<string, string>? DescribeGroup;

        // ── Verbs ──

        /// <summary>
        /// ByModifier: the key that speaks the addressed target without
        /// moving it (S in the filter layer). A speak key is a QUESTION, not a
        /// sweep — it answers now, and a re-press answers again (#264).
        /// </summary>
        public Keys SpeakKey = Keys.None;

        // ── Host hooks ──

        /// <summary>
        /// Offered the entry sentence before it is spoken; true means the host
        /// says it. A layer opened from another program (#749) has it read out
        /// by the screen reader, as the name of what lands in its window.
        /// </summary>
        public Func<string, bool>? TakeEntrySentence;

        /// <summary>
        /// Offered the sentence Enter or Escape closes with; true means the
        /// host says it, later: a screen reader drops what it is saying when
        /// the foreground goes back to another program (#749).
        /// </summary>
        public Func<string, bool>? TakeClosingSentence;

        /// <summary>
        /// Which Shift is physically down right now. Required by ByModifier;
        /// the host reads it at the instant of the press and never tracks a
        /// hold (the JAWS held-key divergence).
        /// </summary>
        public Func<ShiftSide>? ShiftSideNow;

        /// <summary>
        /// Keys the HOST handles while the layer stays live, consumed by the
        /// engine when the host returns true. The universal slice jump lives
        /// here: Shift+letter inside a layer jumps to that slice (#515), and a
        /// layer never invents its own slice-selection mechanism.
        /// </summary>
        public Func<Keys, bool>? HostKeys;

        /// <summary>
        /// Alt chords the HOST takes for this layer; true means handled. Every
        /// other Alt chord is refused with the layer still open, as F1 is
        /// (Noel, 2026-10-21 20:50: "yep, I'd drop alt and f1 as well, I don't
        /// see a need for either"). A chord with F4 is never offered here, so
        /// Alt+F4 always reaches the window.
        /// </summary>
        /// <remarks>
        /// The noise layer's Shift+Alt keys (Noel, 2026-11-07 21:07 to 21:08),
        /// the filter layer's Alt brackets, and the mode layer's Alt+D.
        /// </remarks>
        public Func<Keys, bool>? AltKeys;

        /// <summary>
        /// Escape asks this first: true means the host let go of something it
        /// was holding inside the layer, and the layer stays open.
        /// </summary>
        public Func<bool>? LetGoFirst;

        /// <summary>
        /// For a layer whose switches are the host's (<see cref="HostKeys"/>):
        /// the row's name with the switch's state after it, or null for a chord
        /// that is no switch. Null hook: the engine answers from the layer's
        /// own toggle targets.
        /// </summary>
        public Func<Keys, string, string?>? StatedNameNow;

        /// <summary>
        /// The keys that ACT IN PLACE: the host's list of keys that do their
        /// normal job while the layer stays live. Returning true lets the key
        /// travel on unconsumed (<see cref="ValueLayerKeyResult.PassThrough"/>)
        /// with the layer still open. Asked about Alt chords and F1 too, so a
        /// command the operator moved onto one keeps working in here.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Since #778b this is the ONLY way a key other than Enter, Escape,
        /// the JJ key and Alt+F4 gets past a live layer: everything the layer
        /// does not bind and the host does not name here is refused and the
        /// layer stays (Noel, 2026-10-19 14:35). The shipped hosts name the
        /// verbosity cycle (looked up from the live registry so a remap is
        /// honoured), push to talk and the transmit lock — keys the main
        /// window handles in branches of its own,
        /// which the registry never lists and which #778's first round
        /// swallowed (Codex, 2026-10-19, B1). A host that forgot one would
        /// refuse it, out loud; the routing tests in JJFlexWpf.Tests pin the
        /// shipped list through the real dispatcher. Since #778b round three
        /// the shipped hosts answer true only for a key their OWN table has a
        /// row for (the verbosity cycle), because only then does the host's
        /// dispatcher act on it. Push to talk and the lock are handled by the
        /// main window on Home, and by every WPF dialog's
        /// Window class handler (#778c), BEFORE any layer is asked, so when a
        /// layer is asked about one nothing would act on it, and the host
        /// answers <see cref="DescribeUnavailableHere"/> instead.
        /// </para>
        /// <para>
        /// Asked AFTER every key the layer binds itself, so a layer's own use
        /// of a key always wins. The brackets are not named here: inside a
        /// layer they are the layer's, and only the filter layer moves a filter
        /// with them (Noel, 2026-10-21 06:37: "a random layer shouldn't do
        /// filters").
        /// </para>
        /// </remarks>
        public Func<Keys, bool>? PassThroughKeys;

        /// <summary>
        /// The keys that CONFIRM AND THEN ACT: the layer closes exactly as
        /// Enter closes it (what it did is kept, nothing is put back, the
        /// closed sentence and tone as Enter gives them), and the key then
        /// goes back to the host to act on
        /// (<see cref="ValueLayerKeyResult.ClosedPassThrough"/>), so what it
        /// opens never opens over a live layer. The tuning layer's host opens
        /// the frequency box itself, in whichever window the layer was in,
        /// rather than sending the key on through its own scoped dispatch.
        /// Null in every layer but the tuning layer.
        /// </summary>
        /// <remarks>
        /// Ruled by Noel 2026-12-20 21:53, narrowing #778's 2026-10-19 ruling
        /// (the only ways out are Enter, Escape and the JJ key) for one key in
        /// one layer: "if you hit ctrl+f and you're not in the right layer ...
        /// ctrl+f can go into tuning for sure ... ctrl+f doesn't work the same
        /// way in any other layer", and "it should not complain about step if
        /// we're just asking for a frequency with ctrl+f though". The tuning
        /// layer names the frequency box's chord here, looked up from the live
        /// registry so a remap is honoured. Not over a live layer, because of
        /// #778's 2026-10-21 20:50 ruling (a window opened with a layer still
        /// waiting underneath). Asked after every key the layer binds itself
        /// and before <see cref="PassThroughKeys"/>, and never on first refusal
        /// (<see cref="ValueSubLayer.OfferFirst"/>).
        /// </remarks>
        public Func<Keys, bool>? ConfirmThenActKeys;

        /// <summary>
        /// Does a key this layer did not take MEAN something outside it? The
        /// host answers from the live registry, so a remap is honoured.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Since #778b this decides NOTHING about whether the layer stays —
        /// every key the layer does not take is refused, meaning or not. It
        /// decides only which sentence a refused key hears: a near miss
        /// (#547) is named only for a key with no meaning out there, because
        /// a key that is a command outside (Shift+M, mute all slices) was
        /// pressed on purpose and "M: Mic level" would guess wrong about what
        /// the operator meant.
        /// </para>
        /// <para>
        /// THE REGISTRY IS NOT THE WHOLE KEY MAP — the main window handles push
        /// to talk, the transmit lock and the bracket filter keys in branches
        /// of its own with no registry rows — which is why the keys that must
        /// keep working inside a layer are named in
        /// <see cref="PassThroughKeys"/> rather than inferred from this.
        /// #778's first round inferred them, and swallowed push to talk.
        /// </para>
        /// </remarks>
        public Func<Keys, bool>? MeansSomethingOutside;

        /// <summary>
        /// The recovery line for a key this layer did not take that is one
        /// modifier away from a chord it does have; null when the key is no
        /// near miss. The host owns the words because it owns the layer's key
        /// inventory, which is the same table H lists — one vocabulary, not
        /// two.
        /// </summary>
        /// <remarks>
        /// #547, following the leader layer's #206: "Ctrl+G is not a command.
        /// G: arm or disarm the TX test tone." A key with a near neighbour in
        /// here and no meaning out there is a slipped modifier, not an exit.
        /// Spoken through the engine's own refusal path, so #528 governs it
        /// like every other refusal: the tone alone below Chatty, the words at
        /// every level when the tone cannot sound. Since #778 a non-null
        /// answer no longer decides whether the layer stays — every key the
        /// layer does not take stays — it only picks the sentence, ahead of
        /// <see cref="DescribeUnknownKey"/>, and only for a key that means
        /// nothing outside the layer.
        /// </remarks>
        public Func<Keys, string?>? DescribeNearMiss;

        /// <summary>
        /// The recovery line for a key this layer did not take, that is no
        /// near miss, and that the engine has refused and kept inside (#778):
        /// (key, why) → sentence, or null for the tone alone. The host owns
        /// the words because it owns the layer's name and its key inventory.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Asked AFTER <see cref="DescribeNearMiss"/> and after
        /// <see cref="PickTargetHint"/> when no target is picked: a layer that
        /// selects by letter and has nothing picked answers an unknown letter
        /// with the same list of letters it gives an early arrow, because that
        /// list IS the recovery — it is the sentence Sprint 47's matrix
        /// expected, and it is spoken for Noel's "JJ key, A, Z" exactly.
        /// </para>
        /// <para>
        /// <see cref="ValueLayerRefusal.TypedEntry"/> lets the host say
        /// something useful about a digit — that a typed number does nothing
        /// here and the arrows move the value — rather than the generic line.
        /// Asked only where what is picked takes no typed number
        /// (<see cref="ValueTarget.TakesTypedNumber"/>).
        /// </para>
        /// <para>
        /// Null, and a null answer, fall back to the refusal tone alone —
        /// which is silent when the layer wired no tone either. The shipped
        /// hosts all wire this; the source-scan test in Radios.Tests pins the
        /// count, as it does for the #547 pair.
        /// </para>
        /// </remarks>
        public Func<Keys, ValueLayerRefusal, string?>? DescribeUnknownKey;

        /// <summary>
        /// For a layer whose host keeps its own cursor (the noise layer): what a
        /// typed number would set now, or null for nothing (#778). Null leaves
        /// it to the picked target's <see cref="ValueTarget.TakesTypedNumber"/>.
        /// </summary>
        public Func<TypedNumberTarget?>? TypedNumber;

        /// <summary>
        /// The sentence that tells an operator who typed a number that Shift
        /// with the arrows moves the value in fine steps, or null for none
        /// (#778, Noel 2026-10-19 14:33: "plus a fine-step sentence"). The
        /// engine appends it to the <see cref="ValueLayerRefusal.TypedEntry"/>
        /// line, and only when it is TRUE of what is picked: a layer whose
        /// Shift chooses an edge, or a target with no finer step than its
        /// ordinary one, never hears it. The host owns the words; the engine
        /// owns whether they are true.
        /// </summary>
        public Func<string?>? DescribeFineStep;

        /// <summary>
        /// For a key that acts in place on another route but has no handler on
        /// the one this press arrived by: the sentence that says so, or null
        /// for every other key (#778b round two). Asked right after
        /// <see cref="PassThroughKeys"/> answered no. A non-null answer refuses
        /// the key and keeps the layer, as an ordinary #528 refusal: the low
        /// refusal tone at every verbosity, the sentence at Chatty only. Ruled
        /// by Noel 2026-10-19 20:55, on the model of a DMR radio's beep when it
        /// cannot transmit: the tone should be enough, and the words, when
        /// spoken, very short.
        /// </summary>
        /// <remarks>
        /// The host decides both questions from ONE verdict per key, so
        /// "acts in place here" and "would act in place, but not from here"
        /// cannot drift apart: see <c>KeyCommands.InPlaceVerdictFor</c>.
        /// </remarks>
        public Func<Keys, string?>? DescribeUnavailableHere;

        /// <summary>
        /// H: show this layer's commands as a NAVIGABLE LIST (#519). Returns
        /// true when a surface was shown; false or null falls back to the
        /// spoken help, count first.
        /// </summary>
        public Func<bool>? ListCommands;

        /// <summary>
        /// Shift+slash: open the JJ key tree explorer on this layer (#519).
        /// Returns true when a surface was shown; false or null falls back to
        /// the spoken help, so Shift+slash stays help in every layer (#158).
        /// </summary>
        public Func<bool>? OpenExplorer;

        /// <summary>
        /// Called once at entry; returns the action that puts everything this
        /// layer can touch back the way it was. When supplied, cancel calls
        /// it instead of restoring targets one by one. Required when any
        /// target is <see cref="ValueTarget.Linked"/>.
        /// </summary>
        public Func<Action>? Snapshot;

        /// <summary>
        /// Fires on EVERY close, spoken or silent, including a forced drop —
        /// the host's chance to persist an app-level setting the layer moved
        /// (the PC output volume), which is not a radio write and is safe on
        /// every path.
        /// </summary>
        public Action<ValueLayerExit>? Exited;

        public ValueLayerCues Cues = new ValueLayerCues();
    }

    /// <summary>
    /// The value sub-layer pattern (#305), extracted from its first real
    /// consumer, pan (#304), and extended in Sprint 44 Track I to hold MANY
    /// targets under one contract: the audio layer (#514, pan and volume
    /// merged), the filter layer (#516), and the two-axis form the equalisers
    /// wanted. One mechanism for every value an operator hunts for by ear:
    /// the layer stays live, arrows move the value and it speaks as it
    /// moves, and a deliberate key confirms or cancels. #187 (transmit power)
    /// and #200 (the knob) extend this; they must not re-decide anything
    /// below.
    ///
    /// <para><b>What the pattern settles ONCE — the #305 list:</b></para>
    ///
    /// <para><b>How you get out.</b> Enter confirms and closes. Escape cancels:
    /// everything the layer moved is written back, out loud, and the layer
    /// closes. Ctrl+J confirms silently and hands off to a fresh leader
    /// chord. THOSE ARE THE ONLY WAYS OUT (#778, ruled by Noel 2026-10-19
    /// 14:35). Every other key the layer does not bind is refused and the
    /// layer stays: a stray letter, a digit, Tab, Space, and a real hotkey
    /// such as Ctrl+F alike (one exception since 2026-12-20: the tuning
    /// layer's Ctrl+F confirms as Enter does and then opens the frequency
    /// box, <see cref="ValueSubLayerDefinition.ConfirmThenActKeys"/>).
    /// Until #778b an unhandled key confirmed,
    /// announced the close and travelled on, and the close was cut off by
    /// whatever the key said next, so from the chair the layer sounded open
    /// while the app had closed it. A near miss names its neighbour (#547,
    /// the leader's answer since #206); a key pressed before any target is
    /// picked gets the layer's list of letters, unless it is a command
    /// outside the layer (then the layer's own line); a digit says the arrows
    /// change the value; anything else gets the layer's own recovery line.
    /// Two kinds of key work with the layer still live: Alt+F4, which is the
    /// window's, and the keys the host names
    /// as ACTING IN PLACE (<see cref="ValueSubLayerDefinition.PassThroughKeys"/>)
    /// — the verbosity cycle, so the operator can flip words-versus-numbers
    /// mid-hunt, and, on Home, push to talk and the transmit lock, which the
    /// main window handles in branches the key registry never lists. Every
    /// other Alt chord, F1 and every bracket the layer does not bind are
    /// refused (Noel, 2026-10-21 06:37 and 20:50). In a WPF dialog the two Space chords are taken
    /// by the window ahead of this engine and key the radio (#778c), apart
    /// from Shift+Space over an editable text box, which the window leaves to
    /// the text box and this engine then refuses. A
    /// layer's own use of a key always beats that list.
    /// Confirm never writes; only cancel writes. (Volume mode predated this
    /// pattern and differed — its Escape kept the adjustments and its unknown
    /// keys were swallowed with a hint. That divergence was named as debt in
    /// #305 and is closed: volume is now the audio layer, on this
    /// contract.)</para>
    ///
    /// <para><b>Cancel restores.</b> The layer holds each touched target's
    /// entry value for as long as it is live. An operator who overshoots
    /// always has the way back, and it is always Escape. A layer whose
    /// targets are coordinates on one compound value restores through one
    /// snapshot, because coordinates put back one at a time are nonsense.</para>
    ///
    /// <para><b>What it speaks while moving, and how often.</b> Every nudge
    /// speaks through the speech coalescer (#264, SpeechIntent.Latest, keyed
    /// per target): a held arrow is the sweep case and the tail value wins.
    /// Selecting a target, or asking about one, is a QUESTION and answers
    /// now. A rail is stated once and then dropped; a target with a rail
    /// sentence of its own says why it stopped.</para>
    ///
    /// <para><b>The number always; the words as well, at Chatty.</b> A target
    /// may carry a words form beside its number ("left" beside "Pan 32"). The
    /// number is spoken at every tier — it is what lets an operator recreate a
    /// known arrangement, or step back to where they were — and at Chatty the
    /// words follow it, as colour for someone moving the control by ear. The
    /// form is chosen at speak time, so cycling verbosity mid-layer switches
    /// immediately.</para>
    ///
    /// <para>Chatty used to REPLACE the number with the words, which inverted
    /// the tiers: the verbose one conveyed less, because a word covers a
    /// twenty-point band. Noel ruled it out on 2026-09-05 — "percent is always
    /// better" — and the rule is now the ordinary additive one every other
    /// tier in this app follows (#536).</para>
    ///
    /// <para><b>The operator is told they are in it.</b> Entry and every
    /// closing path announce themselves, entry and close carry earcons, and
    /// the in-layer help — plain H in every layer, Shift+slash too — lists
    /// the keys, count first, without changing anything. Where the host has
    /// a navigable surface (#519) H opens it; otherwise the list is spoken.
    /// The help cue plays BEFORE the surface opens: the surface is modal and
    /// a cue after it closes is a cue for nothing.</para>
    ///
    /// <para><b>A switch is one press.</b> A target with a
    /// <see cref="ValueTarget.ToggleKey"/> flips on that exact chord — the
    /// Ctrl tier of the four-tier grammar (#515) — says its new state, and
    /// leaves the pick alone. It is restored by Escape like anything else
    /// the layer moved, so "everything you moved" stays true (#524).</para>
    ///
    /// <para><b>If the value changes underneath</b> (another client, the front
    /// panel): two hands on one knob means last writer wins. The layer speaks
    /// what IT set — a shadow seeded when the target is first reached and
    /// stepped locally — never a read-back, because the radio setters apply
    /// asynchronously and a read-after-write announces the stale value. The
    /// next nudge moves from the shadow; the by-ear loop self-corrects.</para>
    ///
    /// <para><b>Forced drop.</b> <see cref="Drop"/> closes with no write and
    /// no speech, for the PTT carve-out and a vanished radio. During transmit
    /// a restore write is the wrong side of every safety argument — #187
    /// especially — so a forced drop keeps, never restores.</para>
    ///
    /// <para><b>Placing a value rather than hunting for it.</b> Home is hard
    /// left, End is hard right, and 0 is the centre — the same three keys on
    /// every target, addressed exactly as the arrows address one, so the
    /// filter layer's Left Shift still names the low edge (#522). They are
    /// what Windows already spends those keys on, everywhere else the
    /// operator goes. There is deliberately NO numpad binding: both NVDA and
    /// JAWS claim the pad in their default desktop layouts, and a key
    /// reference that lies to most of its readers is worse than a missing
    /// row.</para>
    ///
    /// <para><b>For #200:</b> the knob host skips <see cref="HandleKey"/> and
    /// drives the semantic surface directly — <see cref="Nudge"/>,
    /// <see cref="Select"/>, <see cref="SelectNext"/>, <see cref="JumpTo(ValueLayerJump)"/>,
    /// <see cref="Confirm"/>, <see cref="Cancel"/>, <see cref="SpeakHelp"/> —
    /// so hardware layers and keyboard layers share one set of decisions.</para>
    /// </summary>
    public sealed class ValueSubLayer
    {
        private sealed class Slot
        {
            public ValueTarget Def = null!;
            public int Shadow;
            public int Entry;
            public bool Seeded;
            public bool Touched;
        }

        private readonly ValueSubLayerDefinition _def;
        private readonly List<Slot> _slots = new List<Slot>();
        private readonly List<Slot> _touchOrder = new List<Slot>();
        private readonly Action? _restore;
        private Slot? _current;
        private string? _group;
        private bool _digitRefused;
        private TypedLayerNumber? _typed;
        private Slot? _addressed;

        /// <summary>A number is being typed: Enter, Escape and Backspace are the layer's, whatever has the focus.</summary>
        public bool IsTypingANumber => _live && _typed != null;
        // Volatile: a write's completion reads it on the command loop (round
        // eight, Codex F3: a completion after Drop must say nothing).
        private volatile bool _live;

        /// <summary>The value at entry — what Escape restores. Single value:
        /// the one target; otherwise the current target, or 0.</summary>
        public int EntryValue => _current?.Entry ?? 0;

        /// <summary>The layer's local shadow of the current target — what it
        /// last set (or seeded).</summary>
        public int CurrentValue => _current?.Shadow ?? 0;

        /// <summary>False once any close path has run.</summary>
        public bool IsLive => _live;

        /// <summary>The targets, in presentation order.</summary>
        public IReadOnlyList<ValueTarget> Targets => _slots.Select(s => s.Def).ToList();

        /// <summary>The selected target, or null when none is (a ByLetter
        /// layer before a letter, every ByModifier layer).</summary>
        public ValueTarget? CurrentTarget => _current?.Def;

        /// <summary>The active group, or null for a layer without groups.</summary>
        public string? CurrentGroup => _group;

        /// <summary>Every target moved since entry (or since its last rebind), in touch order.</summary>
        public IReadOnlyList<ValueTarget> TouchedTargets => _touchOrder.Select(s => s.Def).ToList();

        // ── Test seams. Production defaults emit through ScreenReaderOutput;
        //    tests replace these to read the exact operator-facing sentences
        //    without a speech backend. The POLICY (which form, which intent,
        //    which key) stays in this class either way.
        internal Action<string, string> EmitMove;    // (text, subject) — a sweep, tail wins
        internal Action<string, string> EmitAnswer;  // (text, subject) — a question, answers now
        internal Action<string> EmitSay;             // interrupting one-shot on the layer's status subject
        internal Action<string> EmitRefusal;         // a refusal's words, which pass the verbosity gate (#778b)
        internal Func<VerbosityLevel> VerbosityNow;
        internal Action<string> EmitEcho;            // a key of a number being typed

        private ValueSubLayer(ValueSubLayerDefinition def)
        {
            _def = def;
            _live = true;

            // A value layer is the genuine SWEEP case — held-arrow nudges
            // settle to the tail — so this is Value, not Query. Query answers
            // immediately, which is right for a key that ASKS something and
            // wrong for a value being moved.
            //
            // MERGE RECORD (Sprint 37, Track C ← Track A): this was
            // repeatWhileHeld: true, which Track A removed in favour of the
            // kind. ONE BEHAVIOUR CHANGED and it is worth knowing at the bench:
            // repeatWhileHeld spoke an identical repeat, Value DROPS it. So
            // holding an arrow against a rail now announces the rail ONCE and
            // then goes quiet, rather than restating it. That is the same
            // answer the tuning-step ladder arrived at independently (#302),
            // and the anti-clip gap is what makes a held key a cadence rather
            // than a stutter either way. If a rail should keep speaking, the
            // fix is a rail-specific sentence (ValueTarget.DescribeRail), not
            // a coalescing exemption.
            EmitMove = (text, subject) => ScreenReaderOutput.Speak(
                text,
                Speech.SpeechIntent.Latest,
                VerbosityLevel.Terse,
                coalesceKey: subject,
                kind: Speech.SpeechCoalesceKind.Value,
                subject: subject);
            EmitAnswer = (text, subject) => ScreenReaderOutput.Speak(
                text,
                Speech.SpeechIntent.Latest,
                VerbosityLevel.Terse,
                coalesceKey: subject,
                kind: Speech.SpeechCoalesceKind.Query,
                subject: subject);
            EmitSay = text => ScreenReaderOutput.Speak(
                text,
                Speech.SpeechIntent.Interrupt,
                VerbosityLevel.Terse,
                subject: Speech.SpeechSubject.ValueLayerStatus(_def.Id));
            // A refusal's words have their own route because the verbosity
            // decision for them is already made, in Refuse, by the #528 rule:
            // when they reach here they are either the Chatty teaching
            // sentence or the stand-in for a tone that cannot sound. In the
            // second case they MUST be heard at Off, and EmitSay's Terse tag
            // is exactly what ScreenReaderOutput drops at Off (Codex B4,
            // 2026-10-19: a refused push to talk at Off with sounds off was
            // wholly silent). So they are tagged Critical, past the gate,
            // which is what the leader's own refusal has always done for the
            // same reason (DoLeaderCommand's unknown-key arm). Tagging Critical
            // cannot make a lower level say more: below Chatty, with the tone
            // audible, Refuse returns before it gets here.
            //
            // And it WAITS for the safety turn rather than cutting it (#778b
            // round five). Critical is a verbosity level, not a priority: as a
            // plain interrupt this took the reader from a transmit-safety
            // sentence or an alarm mid-word (Codex, round-four re-verify). Noel
            // ruled that the refusal waits behind safety speech. With nothing
            // safety-shaped speaking or waiting it is spoken at once, exactly
            // as before; otherwise it is said after the last of it. That holds
            // at every level, Chatty included, since the Chatty sentence had
            // the same interrupt.
            EmitRefusal = text => ScreenReaderOutput.SpeakYieldingToSafety(
                text,
                VerbosityLevel.Critical,
                subject: Speech.SpeechSubject.ValueLayerStatus(_def.Id));
            VerbosityNow = () => ScreenReaderOutput.CurrentVerbosity;
            // As a value field echoes the keys of a number typed in it: queued,
            // and past the verbosity gate, because the operator pressed them.
            EmitEcho = text => ScreenReaderOutput.Speak(text, Speech.SpeechIntent.Queue,
                VerbosityLevel.Critical, subject: EntrySubject, additive: true);

            _restore = def.Snapshot?.Invoke();
        }

        /// <summary>
        /// Open a layer: seed, cue and announce. A single-value definition
        /// must carry Read, Apply, Number and DescribeClosed; a multi-target
        /// one, at least one target with Read, Apply and Number, plus
        /// DescribeClosed. Anything else is optional.
        /// </summary>
        public static ValueSubLayer Enter(ValueSubLayerDefinition def)
        {
            var layer = Seed(def);
            layer.AnnounceEntry();
            return layer;
        }

        /// <summary>
        /// Test entry: identical to <see cref="Enter"/> except the speech
        /// seams and the verbosity source are swapped BEFORE the entry
        /// announcement, so the exact entry sentence is capturable. The
        /// policy under test is the production policy — only the emitters
        /// differ.
        /// </summary>
        internal static ValueSubLayer EnterForTest(
            ValueSubLayerDefinition def,
            Action<string, string> emitMove,
            Action<string, string> emitAnswer,
            Action<string> emitSay,
            Func<VerbosityLevel> verbosityNow)
        {
            var layer = Seed(def);
            layer.EmitMove = emitMove;
            layer.EmitAnswer = emitAnswer;
            layer.EmitSay = emitSay;
            // The engine tests read refusals with everything else the layer
            // says. Whether those words pass the PRODUCTION gate is not
            // something a seam can show; ValueLayerRefusalDeliveryTests drives
            // the real route for that.
            layer.EmitRefusal = emitSay;
            layer.EmitEcho = emitSay;
            layer.VerbosityNow = verbosityNow;
            layer.AnnounceEntry();
            return layer;
        }

        private static ValueSubLayer Seed(ValueSubLayerDefinition def)
        {
            if (def == null) throw new ArgumentNullException(nameof(def));
            if (def.DescribeClosed == null)
                throw new ArgumentException("ValueSubLayer definition is missing DescribeClosed", nameof(def));

            var layer = new ValueSubLayer(def);

            if (def.Selection == ValueLayerSelection.Single && def.Targets.Count == 0)
            {
                if (def.Read == null || def.Apply == null || def.Number == null)
                    throw new ArgumentException("ValueSubLayer definition is missing Read, Apply or Number", nameof(def));
                layer._slots.Add(new Slot
                {
                    Def = new ValueTarget
                    {
                        Id = "",
                        Read = def.Read,
                        Apply = def.Apply,
                        Min = def.Min,
                        Max = def.Max,
                        Step = def.Step,
                        FineStep = def.FineStep,
                        Axes = def.Axis == ValueLayerAxis.LeftRight ? ValueLayerAxes.LeftRight : ValueLayerAxes.UpDown,
                        Anchor = def.Anchor,
                        AnchorKeys = def.AnchorKeys,
                        Words = def.Words,
                        Number = def.Number,
                        WrongAxisHint = def.WrongAxisHint,
                    },
                });
            }
            else
            {
                if (def.Targets.Count == 0)
                    throw new ArgumentException("ValueSubLayer definition has no targets", nameof(def));
                foreach (var t in def.Targets)
                {
                    if (t.Read == null || t.Apply == null || t.Number == null)
                        throw new ArgumentException("ValueSubLayer target '" + t.Id + "' is missing Read, Apply or Number", nameof(def));
                    if (t.Linked && def.Snapshot == null)
                        throw new ArgumentException("ValueSubLayer target '" + t.Id + "' is linked but the definition has no Snapshot to restore from", nameof(def));
                    layer._slots.Add(new Slot { Def = t });
                }
                if (def.Selection == ValueLayerSelection.ByModifier && def.ShiftSideNow == null)
                    throw new ArgumentException("A ByModifier ValueSubLayer needs a ShiftSideNow probe", nameof(def));
            }

            layer._group = def.InitialGroup;

            int initial = def.Selection switch
            {
                ValueLayerSelection.Single => 0,
                ValueLayerSelection.ByLeftRight => Math.Max(0, def.InitialTarget),
                ValueLayerSelection.ByLetter => def.InitialTarget,
                _ => -1,
            };
            if (initial >= 0 && initial < layer._slots.Count)
            {
                layer._current = layer._slots[initial];
                layer.EnsureSeeded(layer._current);
            }
            return layer;
        }

        private void AnnounceEntry()
        {
            Tracing.TraceLine("ValueSubLayer(" + _def.Id + "): entered"
                + (_current != null ? " on " + Tag(_current) + " at " + _current.Shadow : "")
                + (_group != null ? " group " + _group : ""), TraceLevel.Info);
            _def.Cues.Entered?.Invoke();
            if (_def.DescribeLayerEntry != null)
                SayEntry(_def.DescribeLayerEntry(this));
            else if (_def.DescribeEntry != null && _current != null)
                SayEntry(_def.DescribeEntry(_current.Shadow, _current.Entry));

            void SayEntry(string text)
            {
                if (_def.TakeEntrySentence?.Invoke(text) != true) EmitSay(text);
            }
        }

        // ────────────────────────────────────────────────────────────────
        //  The keyboard face
        // ────────────────────────────────────────────────────────────────

        /// <summary>
        /// The keyboard face of the layer. Every decision here is the pattern;
        /// see the class remarks before changing any arm.
        /// </summary>
        public ValueLayerKeyResult HandleKey(Keys k) => HandleKey(k, firstRefusalOnly: false);

        /// <summary>
        /// First refusal, for a host with a use of its own for a key the layer
        /// does not bind: the layer's key list, which works the layer's keys
        /// and keeps its own for moving about (#158). The key is run exactly as
        /// <see cref="HandleKey(Keys)"/> runs it, up to the point where every
        /// key this layer binds itself has been tried; a key it does not bind
        /// comes back <see cref="ValueLayerKeyResult.PassThrough"/> with
        /// nothing said, nothing refused and the layer as it was, so the host
        /// acts on it itself. "A layer's own key always wins" (Noel,
        /// 2026-10-21 14:36) then holds there too.
        /// </summary>
        public ValueLayerKeyResult OfferFirst(Keys k) => HandleKey(k, firstRefusalOnly: true);

        private ValueLayerKeyResult HandleKey(Keys k, bool firstRefusalOnly)
        {
            if (!_live) return ValueLayerKeyResult.PassThrough;

            Keys code = k & Keys.KeyCode;
            Keys mods = k & Keys.Modifiers;

            // Bare modifiers never mean anything (the dispatcher filters them
            // too; this is belt and braces for non-keyboard hosts).
            if (code == Keys.None || code == Keys.Menu || code == Keys.ControlKey || code == Keys.ShiftKey)
                return ValueLayerKeyResult.PassThrough;

            // A number being typed takes its own keys first; any other key
            // drops it and then does its own job (#778).
            if (_typed != null && TypeOn(k)) return ValueLayerKeyResult.Handled;

            // A 0 straight after a refused digit is part of the same number, so
            // it is refused like the digit and does not jump to zero (#778).
            if (_digitRefused && k == Keys.D0)
            {
                // Before HostKeys too: the noise layer's 0 switches engines.
                RefuseAndStay(k, ValueLayerRefusal.TypedEntry);
                return ValueLayerKeyResult.Handled;
            }
            if (!firstRefusalOnly) _digitRefused = false;

            // Alt chords and F1: the layer's own, then a command the operator
            // moved onto one that acts in place, then refused, so neither the
            // menu bar nor help opens over a live layer (Noel, 2026-10-21
            // 20:50, "I'd drop alt and f1 as well", newer than the "keep them"
            // of 06:29 that day). Alt+F4 goes on to the window: a layer never
            // holds anybody in.
            bool alt = (k & Keys.Alt) != 0;
            if (alt || code == Keys.F1)
            {
                if (alt && code == Keys.F4) return ValueLayerKeyResult.PassThrough;
                if (alt && _def.AltKeys != null && _def.AltKeys(k)) return ValueLayerKeyResult.Handled;
                if (firstRefusalOnly) return ValueLayerKeyResult.PassThrough;
                if (_def.PassThroughKeys != null && _def.PassThroughKeys(k)) return ValueLayerKeyResult.PassThrough;
                RefuseAndStay(k, ValueLayerRefusal.NowhereToGo);
                return ValueLayerKeyResult.Handled;
            }

            // Ctrl+J hands off to a fresh leader chord: confirm silently, the
            // host arms and announces the leader.
            if (k == (Keys.J | Keys.Control))
            {
                Confirm(speak: false);
                return ValueLayerKeyResult.ClosedHandOff;
            }

            // Escape cancels — by keycode, so a stuck modifier cannot flip
            // "put it back" into "keep it". The one guaranteed exit.
            if (code == Keys.Escape)
            {
                // Something the host is holding of its own (the filter layer's
                // held edge) is let go first; the next Escape cancels.
                if (_def.LetGoFirst?.Invoke() == true) return ValueLayerKeyResult.Handled;
                Cancel(speak: true);
                return ValueLayerKeyResult.Closed;
            }

            // Enter confirms — keycode for the same reason.
            if (code == Keys.Return)
            {
                Confirm(speak: true);
                return ValueLayerKeyResult.Closed;
            }

            // On a value with decimals 0 begins a number, as every other digit
            // does, because 0.7 is typed that way (#1605, ruled by Noel 2026-12-28
            // 10:40). Before the host's keys and the jump, whose 0 it is on every
            // other value. A 0 with nothing after it is a number like any other:
            // Enter sets it, or says the range, and any other key drops it.
            if (k == Keys.D0 && TypedTargetNow()?.Decimals == true && StartTyping(k))
                return ValueLayerKeyResult.Handled;

            // Host-handled keys with the layer live: the universal slice jump
            // (#515). The host re-binds per-slice targets afterwards.
            if (_def.HostKeys != null && _def.HostKeys(k))
                return ValueLayerKeyResult.Handled;

            // Group switch (T / R in the filter layer). Re-pressing the active
            // group's key re-asks for it — a question, answered again.
            if (_def.GroupKeys.TryGetValue(k, out string? group))
            {
                SwitchGroup(group);
                return ValueLayerKeyResult.Handled;
            }

            // Arrows are the layer's home turf. ANY arrow press that names no
            // target hints and stays — an arrow must never eject the operator.
            if (code == Keys.Up || code == Keys.Down || code == Keys.Left || code == Keys.Right)
            {
                HandleArrow(code, mods);
                return ValueLayerKeyResult.Handled;
            }

            // Home, End and 0 PLACE a value instead of hunting for it (#522).
            // Home is hard left / minimum, End is hard right / maximum, 0 is
            // the centre — or zero, on a target that declares no centre. The
            // same three keys on EVERY target, never special-cased to pan,
            // and addressed exactly the way the arrows address one, so the
            // filter layer's Left Shift still names the low edge and
            // Left Shift+Home slams it to its rail.
            //
            // Home used to be the anchor here, which was right while pan was
            // its own mode and Home had no competing meaning. Six of the
            // audio layer's seven targets are ordinary ranges on which
            // Windows already spends Home and End, so the layer was leaving
            // knowledge the operator already had unused, and charging them
            // for a bespoke one instead. NO numpad binding, deliberately:
            // both NVDA and JAWS own the pad in their default desktop
            // layouts (numpad 5 is NVDA's read-current-word, measured at the
            // keyboard), so a Key.Clear row in the key reference would lie to
            // most of the people reading it.
            if (code == Keys.Home || code == Keys.End || code == Keys.D0)
            {
                ValueLayerJump where = code == Keys.Home ? ValueLayerJump.Minimum
                    : code == Keys.End ? ValueLayerJump.Maximum
                    : ValueLayerJump.Centre;

                if (_def.Selection == ValueLayerSelection.ByModifier)
                {
                    // No axis: Home is not a direction, and every target has
                    // a minimum whichever arrow pair moves it.
                    var addressed = AddressedSlot(mods, axis: null);
                    if (addressed != null) JumpSlot(addressed, where);
                    return ValueLayerKeyResult.Handled;
                }
                if (mods == Keys.None)
                {
                    if (_current != null) JumpSlot(_current, where);
                    else Refuse(_def.PickTargetHint?.Invoke());
                    return ValueLayerKeyResult.Handled;
                }
            }

            // Any anchor letter the current target declares — a second bare
            // key onto the centre 0 already reaches.
            if (_current != null && Array.IndexOf(_current.Def.AnchorKeys, k) >= 0)
            {
                JumpSlot(_current, ValueLayerJump.Centre);
                return ValueLayerKeyResult.Handled;
            }

            // The speak verb (ByModifier): which target is a question of
            // which Shift is down right now.
            if (_def.SpeakKey != Keys.None && code == (_def.SpeakKey & Keys.KeyCode)
                && (mods & Keys.Control) == 0)
            {
                SpeakAddressed(mods);
                return ValueLayerKeyResult.Handled;
            }

            // Letter selection (ByLetter): the exact chord, so Ctrl+H picks
            // headphone while plain H is still help.
            if (_def.Selection == ValueLayerSelection.ByLetter)
            {
                var pick = _slots.FirstOrDefault(s => s.Def.SelectKey != Keys.None && s.Def.SelectKey == k);
                if (pick != null)
                {
                    SelectSlot(pick, announce: true);
                    return ValueLayerKeyResult.Handled;
                }
            }

            // Toggles: the exact chord flips the target and says so, and the
            // pick is untouched — Ctrl is the toggle tier (#515), so a switch
            // inside a layer is one press, never "pick it, then arrow".
            var flip = _slots.FirstOrDefault(s => InGroup(s) && s.Def.IsToggle && s.Def.ToggleKey == k);
            if (flip != null)
            {
                ToggleSlot(flip);
                return ValueLayerKeyResult.Handled;
            }

            // Help: plain H lists this layer's commands, as a navigable list
            // where the host has one (#519) and spoken otherwise. Shift+slash
            // opens the tree explorer where the host has one and is help
            // otherwise (#158) — both Oem2 forms, because the bare case alone
            // never fires for "?", the #183 lesson. The cue plays FIRST: the
            // host's surface is modal, and a cue sounded after it closes is
            // the cue for nothing — an operator has already arrowed through
            // the list by then (#524).
            if (k == Keys.H)
            {
                _def.Cues.Help?.Invoke();
                if (_def.ListCommands?.Invoke() != true) SpeakHelpSentence();
                return ValueLayerKeyResult.Handled;
            }
            if (code == Keys.Oem2 && (mods & Keys.Control) == 0)
            {
                _def.Cues.Help?.Invoke();
                if (_def.OpenExplorer?.Invoke() != true) SpeakHelpSentence();
                return ValueLayerKeyResult.Handled;
            }

            // THE LAYER IS MODAL: ENTER, ESCAPE AND THE JJ KEY ARE THE ONLY
            // WAYS OUT (#778, ruled by Noel 2026-10-19 14:35 — "keep it so
            // that only [the way out] is enter, esc, and the jj key"). Every
            // key the layer has not taken by now is refused and the layer
            // stays, except the host's keys that ACT IN PLACE just below, which
            // also keep the layer, and Alt+F4 above.
            //
            // Why not "travel on to mean what it always means", which is what
            // this tail did until #778b: a key that closes the layer and acts
            // says "Audio layer closed" and is then cut off by whatever the
            // key says next — sixteen milliseconds later in Noel's capture —
            // so from the chair the layer sounds open while the app has closed
            // it, and the next key lands somewhere the operator did not believe
            // they were. A real hotkey (Ctrl+F, a band jump on F5) is the same
            // hazard as a stray letter, just with a meaning attached; Tab,
            // Space and the page keys mean things to the focused Home field.
            //
            // THE ROUND-ONE FAILURE MUST NOT COME BACK, and this is how it is
            // kept out. #778's first round refused every key the registry did
            // not list and so swallowed push-to-talk (Codex, 2026-10-19, B1),
            // because the registry is not the whole key map. Refusing "the
            // rest" is safe now only because the keys that work while a layer
            // is open are NAMED by the host, as acting in place, and are asked
            // about here — after every key the layer itself binds, so a
            // layer's own use of a key always wins (Noel 14:36), and before
            // either refusal.
            if (StartTyping(k)) return ValueLayerKeyResult.Handled;

            // First refusal ends here: every key the layer binds has been
            // tried, and what is left is the host's to act on (OfferFirst).
            if (firstRefusalOnly) return ValueLayerKeyResult.PassThrough;

            // A key the host names as confirm-then-act (the tuning layer's
            // Ctrl+F, Noel 2026-12-20 21:53): closed as Enter closes, then the
            // key goes on and does its own job with no layer live.
            if (_def.ConfirmThenActKeys != null && _def.ConfirmThenActKeys(k))
            {
                Tracing.TraceLine("ValueSubLayer(" + _def.Id + "): " + k
                    + " confirms the layer and goes on", TraceLevel.Info);
                Confirm(speak: true);
                return ValueLayerKeyResult.ClosedPassThrough;
            }

            if (_def.PassThroughKeys != null && _def.PassThroughKeys(k))
                return ValueLayerKeyResult.PassThrough;

            // A key that acts in place where its handler is, and that nothing
            // here would act on (#778b rounds two and three, Codex B1 and B2):
            // push to talk pressed in the WinForms log form, where no transmit
            // handler is on the route, or on the main window when its handler
            // has already passed on it (focus outside the Home fields, radio
            // off). Letting it go
            // would hand a transmit chord to whatever control has focus, with
            // the layer still open, while the help promised it keys the radio.
            // So it is refused and the layer stays, and the sentence says the
            // TRUTH about it — not "not a key in this layer", which is false for
            // push to talk. A WPF dialog no longer gets here for the two Space
            // chords: since #778c its Window class handler keys the radio on
            // them before this engine is asked (Noel, 2026-10-21 06:30).
            // Ruled by Noel 2026-10-19 20:55: "I would speak it if on chatty,
            // play a low tone otherwise. If we speak it, make it a very short
            // message, the tone really should be enough, similar to the DMR
            // radios that beep when they can't transmit." So this is the
            // ordinary #528 refusal: the low refusal tone at every verbosity
            // (the earcon gate is the operator's sound switches, not the speech
            // verbosity, so it sounds at Off too) and the very short sentence
            // at Chatty only.
            string? unavailable = _def.DescribeUnavailableHere?.Invoke(k);
            if (!string.IsNullOrEmpty(unavailable))
            {
                Tracing.TraceLine("ValueSubLayer(" + _def.Id + "): refused " + k
                    + " (acts in place, but nothing here would act on it), staying open", TraceLevel.Info);
                Refuse(unavailable);
                return ValueLayerKeyResult.Handled;
            }

            // A bare digit where nothing takes a number gets its own sentence,
            // because the operator who typed one was trying to enter a value
            // (#778's capture: VOX gain picked, then 4, 0). Forwarded, it would START TYPED ENTRY on the
            // main window — "4, 0, 0, Enter" meant as a 400 millisecond VOX
            // delay is 400 kilohertz — so it is refused like everything else,
            // and says what does work instead.
            if (IsTypedEntryKey(k))
            {
                _digitRefused = true;
                RefuseAndStay(k, ValueLayerRefusal.TypedEntry);
                return ValueLayerKeyResult.Handled;
            }

            RefuseAndStay(k, ValueLayerRefusal.NowhereToGo);
            return ValueLayerKeyResult.Handled;
        }

        // ── A typed number (#778, ruled by Noel 2026-12-27 13:03: "yes put it in") ──

        private string EntrySubject => Speech.SpeechSubject.ValueEntry("layer " + _def.Id);

        /// <summary>
        /// Begin a number, where what is picked takes one. A 0 on the main row
        /// gets here only on a value with decimals (#1605): on any other it is
        /// the jump to the centre, or the host's own key. A digit the
        /// operator has moved a command onto stays that command.
        /// </summary>
        private bool StartTyping(Keys k)
        {
            if (TypedLayerNumber.CharOf(k) is not char c) return false;
            if (_def.PassThroughKeys?.Invoke(k) == true) return false;
            if (TypedTargetNow() is not { } target) return false;
            var number = new TypedLayerNumber(target);
            if (!number.Take(c)) return false;
            _typed = number;
            Echo(c);
            return true;
        }

        /// <summary>One key while a number is being typed. False, with the number dropped, for a key that is no part of it.</summary>
        private bool TypeOn(Keys k)
        {
            var number = _typed!;
            Keys code = k & Keys.KeyCode;
            if (code == Keys.Escape)
            {
                StopTyping("dropped by Escape");
                EmitSay(Lexicon.Get("audio.field.cancelled"));
                return true;
            }
            if (code == Keys.Return)
            {
                StopTyping("entered");
                Enter(number);
                return true;
            }
            if (k == Keys.Back)
            {
                number.TakeBack();
                if (number.Empty) StopTyping("taken back");
                EmitEcho(Lexicon.Get("audio.field.delete"));
                return true;
            }
            if (TypedLayerNumber.CharOf(k) is char c)
            {
                // A character that cannot stand here is refused and the number
                // kept: dropping it would leave the rest of a "2.5" as a 5.
                if (number.Take(c)) Echo(c);
                else RefuseAndStay(k, ValueLayerRefusal.NowhereToGo);
                return true;
            }
            StopTyping("dropped by " + k);
            return false;
        }

        private void Echo(char c)
        {
            // The echo names the key itself, so it is not named twice (#778).
            Speech.PressedKeyName.NotAPress();
            EmitEcho(c switch
            {
                '.' => Lexicon.Get("audio.field.point"),
                '-' => Lexicon.Get("audio.field.minus"),
                _ => c.ToString(),
            });
        }

        private void StopTyping(string how)
        {
            _typed = null;
            ScreenReaderOutput.Supersede(EntrySubject, "the typed number was " + how);
        }

        /// <summary>A key list moved while a number was being typed: the arrow it moved on drops the number, as it does in the layer.</summary>
        public void DropTypedNumber()
        {
            if (_typed != null) StopTyping("dropped by the key list");
        }

        /// <summary>Set the typed number, or say the range it is outside. Never clamped: the operator typed what they meant.</summary>
        private void Enter(TypedLayerNumber number)
        {
            var target = number.Target;
            if (number.Value is not double v || v < target.Min || v > target.Max)
            {
                Tracing.TraceLine("ValueSubLayer(" + _def.Id + "): typed number refused, " + target.Min + " to " + target.Max, TraceLevel.Info);
                _def.Cues.Invalid?.Invoke();
                // At every verbosity: the range is the answer, not a hint.
                EmitRefusal(Lexicon.Get("audio.value_layer.number_range",
                    ("low", TypedLayerNumber.Text(target.Min)), ("high", TypedLayerNumber.Text(target.Max))));
                return;
            }
            Tracing.TraceLine("ValueSubLayer(" + _def.Id + "): typed " + v, TraceLevel.Info);
            target.Set(v);
        }

        /// <summary>
        /// What a typed number would set: the host's own cursor, or the picked
        /// target. In a layer that picks by modifier nothing stays picked, so
        /// it is the edge or width last moved or asked about.
        /// </summary>
        private TypedNumberTarget? TypedTargetNow()
        {
            if (_def.TypedNumber != null) return _def.TypedNumber();
            var s = _def.Selection == ValueLayerSelection.ByModifier ? _addressed : _current;
            if (s == null || !s.Def.TakesTypedNumber || !InGroup(s)) return null;
            int Reach(int end) => s.Def.Constrain?.Invoke(end) ?? end;
            int grain = s.Def.TypedGrain;
            return new TypedNumberTarget
            {
                Min = Reach(s.Def.Min),
                Max = Reach(s.Def.Max),
                Set = v => PlaceSlot(s, (int)Math.Round(v / grain) * grain, "typed", EmitAnswer),
            };
        }

        /// <summary>
        /// Alt pressed and let go on its own, which Windows turns into a request
        /// for the menu bar without the layer ever being asked about a key. The
        /// host's window calls this instead of opening the bar: refused as any
        /// Alt chord is, layer still open.
        /// </summary>
        public void RefuseMenuBar()
        {
            if (_live) RefuseAndStay(Keys.Alt | Keys.Menu, ValueLayerRefusal.NowhereToGo);
        }

        /// <summary>
        /// The keys that START typed entry on the main window, established from
        /// its handlers and not from a brief (#778): a bare digit on either
        /// row. In <c>JJFlexWpf/FreqOutHandlers.cs</c>, <c>CharFor</c> turns
        /// <c>Key.D0..D9</c> and <c>Key.NumPad0..NumPad9</c> into the digit
        /// character when no modifier but Shift is down, and a shifted digit or
        /// any Ctrl/Alt/Win chord into nothing; <c>HandleQuickTypeKey</c> then
        /// starts quick-type frequency entry on any digit character, from both
        /// the Classic and the Modern tuning handler. The same bare digit jumps
        /// to a slice on the pan field and begins number entry on a value box.
        /// The decimal point and minus are NOT here: neither starts frequency
        /// entry (the point is accepted only once an entry is open). Since
        /// #778b they are refused anyway, with the layer's ordinary line,
        /// because every key the layer does not take is.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Bare <c>0</c> never reaches this — it is the centre jump (#522), or on
        /// a value with decimals the start of a number, and is handled above. <c>NumPad0</c> does reach it, deliberately: there
        /// is no numpad binding in a value layer, because both NVDA and JAWS own
        /// the pad in their desktop layouts. Only keypad DIGIT key events are
        /// meant: with NumLock off the pad reports arrows, Home and End, which
        /// do their layer jobs, and keypad Enter confirms. Where what is picked
        /// takes a typed number, <see cref="StartTyping"/> has these first.
        /// </para>
        /// <para>
        /// The host's in-place list (<see cref="ValueSubLayerDefinition.PassThroughKeys"/>)
        /// is consulted before this: a digit the operator has remapped onto
        /// the verbosity-cycle chord cycles verbosity with the layer live and
        /// never reaches the digit refusal. That command consumes the key, so
        /// it cannot start an entry; the guarantee is "a digit never leaves
        /// the layer to start typed entry", not "a digit is always refused".
        /// </para>
        /// </remarks>
        internal static bool IsTypedEntryKey(Keys k)
        {
            if ((k & Keys.Modifiers) != Keys.None) return false;
            Keys code = k & Keys.KeyCode;
            return (code >= Keys.D1 && code <= Keys.D9)
                || (code >= Keys.NumPad0 && code <= Keys.NumPad9);
        }

        /// <summary>
        /// Refuse a key the layer did not take and keep the layer live (#778),
        /// choosing the recovery sentence in a fixed order: the near-miss line
        /// when the key is one modifier from a chord in here and means nothing
        /// out there (#547); the pick-a-target list when the layer selects by
        /// letter and nothing is picked yet, because that list is the recovery
        /// and is the sentence Noel's "JJ key, A, Z" should have heard, but
        /// never for a key that is a command outside the layer (Noel
        /// 2026-12-20 21:53); the
        /// host's own line for the given reason otherwise. <see cref="Refuse"/>
        /// then applies #528: the tone alone below Chatty, the words at every
        /// level when the tone cannot sound.
        /// </summary>
        /// <remarks>
        /// <para>
        /// The near miss is offered only for a key with no meaning outside
        /// the layer, as #547 has always had it. A key that IS a command out
        /// there (Shift+M, mute all slices, one modifier from M) was pressed on
        /// purpose; telling the operator "M: Mic level" would guess wrong
        /// about what they meant, so it gets the layer's plain line instead.
        /// </para>
        /// <para>
        /// A typed number may also be told how to move in fine steps
        /// (<see cref="ValueSubLayerDefinition.DescribeFineStep"/>), but only
        /// when that is true of what is picked: see
        /// <see cref="FineStepIsReal"/>.
        /// </para>
        /// </remarks>
        private void RefuseAndStay(Keys k, ValueLayerRefusal why)
        {
            // A key that is a command outside the layer (Ctrl+F, F2, Ctrl+/)
            // was pressed on purpose for that command, so neither a near miss
            // nor the pick-a-target list answers it: it gets the layer's own
            // line, "Not a key in the X layer. Press H ...", whether or not a
            // target is picked. Ruled by Noel 2026-12-20 21:53: "it should not
            // complain about step if we're just asking for a frequency". The
            // pick list stays for a key that means nothing out there.
            bool commandOutside = _def.MeansSomethingOutside?.Invoke(k) ?? false;
            string? hint = why == ValueLayerRefusal.NowhereToGo && !commandOutside
                ? _def.DescribeNearMiss?.Invoke(k)
                : null;
            string chosen = "near miss";
            if (string.IsNullOrEmpty(hint) && _current == null && !commandOutside)
            {
                hint = _def.PickTargetHint?.Invoke();
                chosen = "pick-a-target list";
            }
            if (string.IsNullOrEmpty(hint))
            {
                hint = _def.DescribeUnknownKey?.Invoke(k, why);
                chosen = "layer's own line";

                if (!string.IsNullOrEmpty(hint) && why == ValueLayerRefusal.TypedEntry && FineStepIsReal(_current))
                {
                    string? fine = _def.DescribeFineStep?.Invoke();
                    if (!string.IsNullOrEmpty(fine))
                    {
                        hint = hint + " " + fine;
                        chosen = "layer's own line and the fine step";
                    }
                }
            }
            if (string.IsNullOrEmpty(hint)) chosen = "tone alone";

            Tracing.TraceLine("ValueSubLayer(" + _def.Id + "): refused " + k + " (" + why
                + "), staying open, " + chosen, TraceLevel.Info);
            Refuse(hint);
        }

        /// <summary>
        /// Is "Shift with the arrows moves it in fine steps" TRUE of this
        /// target, in this layer? Only where the arrow handler gives Shift the
        /// fine step (<see cref="HandleArrow"/>: a single-value layer, or one
        /// that selects by letter, where Shift with any arrow the target takes
        /// is <c>NudgeSlot(..., fine: true)</c>), and only where the fine step
        /// is actually smaller than the ordinary one. The filter layer spends
        /// Shift on choosing an edge, a left-right layer refuses Shift with Left
        /// and Right, and a target whose step is already one (the speech
        /// processor's three modes, the PC output in decibels) has no finer
        /// step to offer — saying so there would be a sentence the next press
        /// contradicts.
        /// </summary>
        private bool FineStepIsReal(Slot? s)
        {
            if (s == null) return false;
            if (_def.Selection != ValueLayerSelection.Single && _def.Selection != ValueLayerSelection.ByLetter)
                return false;
            if (s.Def.Axes == ValueLayerAxes.None) return false;
            int coarse = s.Def.StepNow?.Invoke() ?? s.Def.Step;
            return s.Def.FineStep > 0 && s.Def.FineStep < coarse;
        }

        private void HandleArrow(Keys code, Keys mods)
        {
            ValueLayerAxes axis = (code == Keys.Left || code == Keys.Right) ? ValueLayerAxes.LeftRight : ValueLayerAxes.UpDown;
            int direction = (code == Keys.Right || code == Keys.Up) ? +1 : -1;
            bool plain = mods == Keys.None;
            bool shiftOnly = mods == Keys.Shift;

            switch (_def.Selection)
            {
                case ValueLayerSelection.ByModifier:
                {
                    var slot = AddressedSlot(mods, axis);
                    if (slot != null) NudgeSlot(slot, direction, fine: false);
                    return;
                }

                case ValueLayerSelection.ByLeftRight:
                    if (axis == ValueLayerAxes.LeftRight)
                    {
                        if (!plain) { Refuse(HintFor(_current)); return; }
                        SelectNext(direction);
                        return;
                    }
                    if (!(plain || shiftOnly) || _current == null) { Refuse(HintFor(_current)); return; }
                    NudgeSlot(_current, direction, fine: shiftOnly);
                    return;

                case ValueLayerSelection.ByLetter:
                    if (_current == null)
                    {
                        Refuse(_def.PickTargetHint?.Invoke());
                        return;
                    }
                    if (!(plain || shiftOnly) || (_current.Def.Axes & axis) == 0)
                    {
                        Refuse(HintFor(_current));
                        return;
                    }
                    NudgeSlot(_current, direction, fine: shiftOnly);
                    return;

                default: // Single
                    if (_current != null && (plain || shiftOnly) && (_current.Def.Axes & axis) != 0)
                    {
                        NudgeSlot(_current, direction, fine: shiftOnly);
                        return;
                    }
                    Refuse(HintFor(_current));
                    return;
            }
        }

        /// <summary>
        /// The target a <see cref="ValueLayerSelection.ByModifier"/> press
        /// names: which Shift is physically down picks the edge, Ctrl picks
        /// the width, neither picks the whole. <paramref name="axis"/>
        /// narrows it to the targets that arrow pair moves; a JUMP passes
        /// null, because Home is not a direction and every target has a
        /// minimum whichever pair walks it.
        /// </summary>
        /// <returns>
        /// Null when nothing was named — having already refused OUT LOUD, so
        /// the caller only has to decide what to do with a target it got.
        /// </returns>
        private Slot? AddressedSlot(Keys mods, ValueLayerAxes? axis)
        {
            bool ctrl = (mods & Keys.Control) != 0;
            ShiftSide side = ShiftSide.None;
            if ((mods & Keys.Shift) != 0)
            {
                side = _def.ShiftSideNow!();
                if (side == ShiftSide.None || side == ShiftSide.Both)
                {
                    // The Shift bit says a Shift was down; the probe cannot
                    // say which. Refuse and say so — moving the wrong edge
                    // silently is the invisible failure.
                    Refuse(_def.WhichShiftHint?.Invoke());
                    return null;
                }
            }
            var slot = _slots.FirstOrDefault(s => InGroup(s)
                && (axis == null || (s.Def.Axes & axis.Value) != 0)
                && s.Def.Shift == side && s.Def.Ctrl == ctrl);
            if (slot == null) Refuse(_def.NoVerbHint?.Invoke() ?? _def.WrongAxisHint?.Invoke());
            return slot;
        }

        /// <summary>
        /// Answer a key the layer did not accept: the invalid tone, always,
        /// and the hint only where verbosity asks for hints (#528). Below
        /// Chatty the tone is the whole answer — unless the host says the
        /// tone cannot sound, in which case the hint is spoken at every level,
        /// Off included, so the refusal is never silent. A layer that wires no
        /// tone at all gets the words at every level for the same reason. The
        /// layer stays open either way; verbosity changes what is said, never
        /// what happens.
        /// </summary>
        /// <remarks>
        /// The words go out through <see cref="EmitRefusal"/>, not
        /// <see cref="EmitSay"/>: the level decision is made HERE, so the
        /// route must not make a second one. Until #778b round four it went
        /// through EmitSay, whose Terse tag the speech gate drops at Off, and
        /// "spoken at every level" was false at the one level where nothing
        /// else could be heard. Noel, 2026-10-19 21:18, on a refused push to
        /// talk at Off with sounds off: "yes, we'd need to let the user know
        /// somehow". Every refusal in this class comes through here: the
        /// in-place keys nothing here would act on (push to talk, the
        /// transmit lock, the brackets), a key the layer does not bind and
        /// its near miss, a typed number, an arrow before a target is picked,
        /// the wrong arrow pair, a Shift whose side cannot be read, a
        /// modifier that names no target, and Home, End or 0 before a pick.
        /// A refusal whose host supplies no sentence at all is still the
        /// tone alone; there are no words to stand in.
        /// </remarks>
        private void Refuse(string? hint)
        {
            bool toneWillSound = _def.Cues.Invalid != null && (_def.Cues.Audible?.Invoke() ?? true);
            _def.Cues.Invalid?.Invoke();
            if (string.IsNullOrEmpty(hint)) return;
            if (Speech.RefusalVoice.ToneStandsAlone(VerbosityNow(), toneWillSound)) return;
            EmitRefusal(hint!);
        }

        private string? HintFor(Slot? s)
            => s?.Def.WrongAxisHint?.Invoke() ?? _def.WrongAxisHint?.Invoke();

        // ────────────────────────────────────────────────────────────────
        //  The semantic surface — what a knob host drives directly (#200)
        // ────────────────────────────────────────────────────────────────

        /// <summary>
        /// Move the current target one step and speak the new position.
        /// Clamps at the rails; the rail is stated once.
        /// </summary>
        public void Nudge(int direction, bool fine)
        {
            if (!_live || _current == null) return;
            NudgeSlot(_current, direction, fine);
        }

        /// <summary>Move a named target one step, whether or not it is selected.</summary>
        public void Nudge(ValueTarget target, int direction, bool fine)
        {
            if (!_live) return;
            var slot = SlotOf(target);
            if (slot != null) NudgeSlot(slot, direction, fine);
        }

        /// <summary>Make a target current and announce it, as its letter would.</summary>
        public void Select(ValueTarget target)
        {
            if (!_live) return;
            var slot = SlotOf(target);
            if (slot != null) SelectSlot(slot, announce: true);
        }

        /// <summary>
        /// Step the selection through the targets in order (the two-axis
        /// form). Clamps at the ends: the end target is announced again,
        /// which the coalescer states once.
        /// </summary>
        public void SelectNext(int direction)
        {
            if (!_live || _slots.Count == 0) return;
            // A toggle is flipped by its chord, never stepped onto: it has
            // no arrows to offer once selected.
            var visible = _slots.Where(s => InGroup(s) && !s.Def.IsToggle).ToList();
            if (visible.Count == 0) return;
            int index = _current == null ? -1 : visible.IndexOf(_current);
            int next = Math.Clamp(index + direction, 0, visible.Count - 1);
            SelectSlot(visible[next], announce: true);
        }

        /// <summary>Switch the active group and announce it.</summary>
        public void SwitchGroup(string group)
        {
            string said = SwitchGroupUnsaid(group);
            if (said.Length > 0) EmitSay(said);
        }

        /// <summary>
        /// Switch the active group and hand back what it would have announced,
        /// for a host whose own sentence comes first (the slice jump, #1575).
        /// </summary>
        public string SwitchGroupUnsaid(string group)
        {
            if (!_live) return "";
            _group = group;
            _addressed = null;
            Tracing.TraceLine("ValueSubLayer(" + _def.Id + "): group " + group, TraceLevel.Info);
            if (_current != null && !InGroup(_current)) _current = null;
            return _def.DescribeGroup?.Invoke(group) ?? "";
        }

        /// <summary>
        /// Place the current target at one end of its range, or at its
        /// centre, and speak where it landed (#522). A jump is not a nudge:
        /// it lands ON the rail on purpose, so it never sounds the rail cue.
        /// </summary>
        public void JumpTo(ValueLayerJump where)
        {
            if (!_live || _current == null) return;
            JumpSlot(_current, where);
        }

        /// <summary>Place a named target, whether or not it is selected.</summary>
        public void JumpTo(ValueTarget target, ValueLayerJump where)
        {
            if (!_live) return;
            var slot = SlotOf(target);
            if (slot != null) JumpSlot(slot, where);
        }

        /// <summary>Jump the current target to its centre (pan: centre) and speak it.</summary>
        public void JumpToAnchor() => JumpTo(ValueLayerJump.Centre);

        /// <summary>
        /// Speak the current state and the keys without changing anything —
        /// the on-demand answer to "which control am I holding?" (#200).
        /// </summary>
        public void SpeakHelp()
        {
            if (!_live) return;
            _def.Cues.Help?.Invoke();
            SpeakHelpSentence();
        }

        /// <summary>
        /// Flip a toggle target and speak its new state, as its chord would
        /// (#200). A target without a <see cref="ValueTarget.ToggleKey"/> is
        /// not a switch and is left alone.
        /// </summary>
        public void Toggle(ValueTarget target)
        {
            if (!_live) return;
            var slot = SlotOf(target);
            if (slot != null && slot.Def.IsToggle) ToggleSlot(slot);
        }

        /// <summary>The spoken help, with no cue — the keyboard face plays the
        /// cue itself, ahead of whatever surface the host opens.</summary>
        private void SpeakHelpSentence()
        {
            if (_def.DescribeLayerHelp != null)
                EmitSay(_def.DescribeLayerHelp(this));
            else if (_def.DescribeHelp != null && _current != null)
                EmitSay(_def.DescribeHelp(_current.Shadow, _current.Entry));
        }

        /// <summary>Speak one target's selection sentence without moving it — a question.</summary>
        public void SpeakTarget(ValueTarget target)
        {
            if (!_live) return;
            var slot = SlotOf(target);
            if (slot == null) return;
            EnsureSeeded(slot);
            if (slot.Def.Linked) slot.Shadow = slot.Def.Read!();
            EmitAnswer(DescribeSelection(slot), SubjectOf(slot));
        }

        /// <summary>
        /// Keep the current values and close. Writes nothing — everything is
        /// already applied — which is what makes confirm safe on every path,
        /// including mid-transmit.
        /// </summary>
        public void Confirm(bool speak)
        {
            if (!_live) return;
            _live = false;
            Tracing.TraceLine("ValueSubLayer(" + _def.Id + "): confirmed"
                + (_current != null ? " at " + _current.Shadow : "")
                + ", touched " + _touchOrder.Count, TraceLevel.Info);
            if (speak)
            {
                _def.Cues.Closed?.Invoke();
                SayClosing(_def.DescribeClosed!());
            }
            _def.Exited?.Invoke(ValueLayerExit.Confirmed);
        }

        private void SayClosing(string text)
        {
            if (_def.TakeClosingSentence?.Invoke(text) != true) EmitSay(text);
        }

        /// <summary>
        /// Put every touched target back to its entry value, out loud, and
        /// close. The only path that writes on the way out.
        /// </summary>
        public void Cancel(bool speak)
        {
            if (!_live) return;
            _live = false;

            var restored = new List<ValueTargetRestore>();
            if (_restore != null)
            {
                _restore();
                foreach (var s in _touchOrder)
                {
                    s.Shadow = s.Entry;
                    restored.Add(new ValueTargetRestore(s.Def, s.Entry));
                }
            }
            else
            {
                foreach (var s in _touchOrder)
                {
                    s.Shadow = s.Entry;
                    s.Def.Apply!(s.Entry);
                    restored.Add(new ValueTargetRestore(s.Def, s.Entry));
                }
            }
            Tracing.TraceLine("ValueSubLayer(" + _def.Id + "): cancelled, restored " + restored.Count, TraceLevel.Info);

            if (speak)
            {
                _def.Cues.Closed?.Invoke();
                string text;
                if (_def.DescribeLayerRestored != null)
                    text = _def.DescribeLayerRestored(this, restored);
                else if (_def.DescribeRestored != null && _current != null)
                    text = _def.DescribeRestored(_current.Entry);
                else
                    text = _def.DescribeClosed!();
                SayClosing(text);
            }
            _def.Exited?.Invoke(ValueLayerExit.Cancelled);
        }

        /// <summary>
        /// A JJ Flexible dialog took the keyboard: keep what is applied, as
        /// <see cref="Confirm"/> does, and close on the layer's closing tone
        /// alone. A sentence here would be flushed by the window change that
        /// caused it (#846).
        /// </summary>
        public void CloseForAnotherWindow()
        {
            if (!_live) return;
            _def.Cues.Closed?.Invoke();
            Confirm(speak: false);
        }

        /// <summary>
        /// Close with no write and no speech: the radio went away, or PTT
        /// safety took Escape. A forced drop keeps, never restores — a
        /// restore is a write, and mid-transmit is no time to write.
        /// </summary>
        public void Drop()
        {
            if (!_live) return;
            _live = false;
            Tracing.TraceLine("ValueSubLayer(" + _def.Id + "): dropped", TraceLevel.Info);
            _def.Exited?.Invoke(ValueLayerExit.Dropped);
        }

        /// <summary>
        /// Forget what the matching targets held — after a slice jump, the
        /// per-slice ones — so they re-seed from the new context. What was
        /// done to them before the jump is kept, not restored: the old slice
        /// was confirmed the moment the operator left it. The current target,
        /// if it re-binds, is announced again on its new context.
        /// </summary>
        public void Rebind(Func<ValueTarget, bool> affected)
        {
            string said = RebindUnsaid(affected);
            if (said.Length > 0) EmitAnswer(said, SubjectOf(_current!));
        }

        /// <summary>
        /// <see cref="Rebind"/>, handing back what it would have announced
        /// (empty when the current target was not affected), for a host whose
        /// own sentence comes first (the slice jump, #1575).
        /// </summary>
        public string RebindUnsaid(Func<ValueTarget, bool> affected)
        {
            string said = "";
            if (!_live) return said;
            foreach (var s in _slots.Where(s => affected(s.Def)).ToList())
            {
                s.Seeded = false;
                s.Touched = false;
                _touchOrder.Remove(s);
                if (s == _current)
                {
                    EnsureSeeded(s);
                    said = DescribeSelection(s);
                }
            }
            return said;
        }

        // ────────────────────────────────────────────────────────────────
        //  Reading the layer, for the host's sentences
        // ────────────────────────────────────────────────────────────────

        /// <summary>The layer's shadow of a target (seeding it if it has not been reached).</summary>
        public int ValueOf(ValueTarget target)
        {
            var s = SlotOf(target);
            if (s == null) return 0;
            EnsureSeeded(s);
            return s.Def.Linked ? s.Def.Read!() : s.Shadow;
        }

        /// <summary>What Escape would put a target back to.</summary>
        public int EntryOf(ValueTarget target)
        {
            var s = SlotOf(target);
            if (s == null) return 0;
            EnsureSeeded(s);
            return s.Entry;
        }

        /// <summary>Has this target been moved since entry (or its last rebind)?</summary>
        public bool WasTouched(ValueTarget target) => SlotOf(target)?.Touched ?? false;

        /// <summary>
        /// The current target's value in the form the operator's verbosity
        /// asks for: the number at every tier (precise, repeatable), with the
        /// words after it at Chatty and above (interpretable). A target with
        /// no words form gets the number everywhere.
        /// </summary>
        public string FormValue() => _current == null ? "" : FormOf(_current, _current.Shadow);

        /// <summary>The verbosity-chosen form of any value on the current target's scale.</summary>
        public string FormOf(int value) => _current == null ? value.ToString() : FormOf(_current, value);

        /// <summary>The verbosity-chosen form of a value on a named target's scale.</summary>
        public string FormOf(ValueTarget target, int value)
        {
            var s = SlotOf(target);
            return s == null ? value.ToString() : FormOf(s, value);
        }

        /// <summary>The selection sentence for a target, as its letter would say it.</summary>
        public string DescribeTarget(ValueTarget target)
        {
            var s = SlotOf(target);
            if (s == null) return "";
            EnsureSeeded(s);
            if (s.Def.Linked) s.Shadow = s.Def.Read!();
            return DescribeSelection(s);
        }

        // ────────────────────────────────────────────────────────────────
        //  Internals
        // ────────────────────────────────────────────────────────────────

        private Slot? SlotOf(ValueTarget target) => _slots.FirstOrDefault(s => ReferenceEquals(s.Def, target));

        private bool InGroup(Slot s) => _group == null || s.Def.Group == null || s.Def.Group == _group;

        private string Tag(Slot s) => string.IsNullOrEmpty(s.Def.Id) ? _def.Id : _def.Id + ":" + s.Def.Id;

        private string SubjectOf(Slot s) => Speech.SpeechSubject.ValueLayer(_def.Id, s.Def.Id);

        private void EnsureSeeded(Slot s)
        {
            if (s.Seeded) return;
            s.Shadow = Math.Clamp(s.Def.Read!(), s.Def.Min, s.Def.Max);
            s.Entry = s.Shadow;
            s.Seeded = true;
        }

        private void Touch(Slot s)
        {
            if (!s.Touched)
            {
                s.Touched = true;
                _touchOrder.Add(s);
            }
        }

        private void SelectSlot(Slot s, bool announce)
        {
            _current = s;
            EnsureSeeded(s);
            if (s.Def.Linked) s.Shadow = s.Def.Read!();
            Tracing.TraceLine("ValueSubLayer(" + Tag(s) + "): selected at " + s.Shadow, TraceLevel.Info);
            if (announce) EmitAnswer(DescribeSelection(s), SubjectOf(s));
        }

        private void NudgeSlot(Slot s, int direction, bool fine)
        {
            _addressed = s;
            EnsureSeeded(s);
            if (s.Def.Linked) s.Shadow = s.Def.Read!();

            int step = fine ? s.Def.FineStep : (s.Def.StepNow?.Invoke() ?? s.Def.Step);
            int before = s.Shadow;
            int next = Math.Clamp(s.Shadow + direction * step, s.Def.Min, s.Def.Max);
            if (s.Def.Constrain != null) next = s.Def.Constrain(next);

            if (next != before)
            {
                s.Shadow = next;
                Touch(s);
                if (s.Def.ApplyThenSay != null)
                {
                    // The host says the move once the write has happened (#747
                    // round six), and only while this layer is still open
                    // (round eight): after Drop or Confirm it says nothing.
                    string subject = SubjectOf(s);
                    s.Def.ApplyThenSay(next, said => { if (_live) EmitMove(said, subject); });
                    return;
                }
                s.Def.Apply!(next);
                EmitMove(FormOf(s, next), SubjectOf(s));
                return;
            }

            // The rail. Stated once — the coalescer drops the identical
            // repeat — unless the target has a rail sentence, which says why.
            _def.Cues.Rail?.Invoke();
            EmitMove(s.Def.DescribeRail?.Invoke(next) ?? FormOf(s, next), SubjectOf(s));
        }

        /// <summary>
        /// Place one target rather than stepping it (#522). The clamp and
        /// the constraint are the nudge's own, so a jump can never land
        /// somewhere a nudge could not reach — a transmit edge asked for its
        /// maximum stops against the other edge, exactly as walking it does.
        /// </summary>
        /// <remarks>
        /// It speaks the plain form and never the rail sentence: landing on
        /// the rail is the whole point of Home and End, and "at the limit"
        /// reports a refusal. Nothing sounds the rail cue for the same
        /// reason.
        /// </remarks>
        private void JumpSlot(Slot s, ValueLayerJump where) => PlaceSlot(s, where switch
        {
            ValueLayerJump.Minimum => s.Def.Min,
            ValueLayerJump.Maximum => s.Def.Max,
            _ => s.Def.Anchor ?? 0,
        }, "jumped " + where, EmitMove);

        private void PlaceSlot(Slot s, int wanted, string how, Action<string, string> emit)
        {
            _addressed = s;
            EnsureSeeded(s);
            if (s.Def.Linked) s.Shadow = s.Def.Read!();

            int before = s.Shadow;
            int next = Math.Clamp(wanted, s.Def.Min, s.Def.Max);
            if (s.Def.Constrain != null) next = s.Def.Constrain(next);

            s.Shadow = next;
            if (s.Def.ApplyThenSay != null && (next != before || !s.Def.Linked))
            {
                // The host says where the jump landed once the write has
                // happened (#747 round six).
                Touch(s);
                Tracing.TraceLine("ValueSubLayer(" + Tag(s) + "): " + how + " to " + next, TraceLevel.Info);
                string subject = SubjectOf(s);
                s.Def.ApplyThenSay(next, said => { if (_live) emit(said, subject); });
                return;
            }
            if (next != before || !s.Def.Linked)
            {
                s.Def.Apply!(next);
                Touch(s);
            }
            Tracing.TraceLine("ValueSubLayer(" + Tag(s) + "): " + how + " to " + next, TraceLevel.Info);
            emit(FormOf(s, next), SubjectOf(s));
        }

        /// <summary>
        /// Flip a switch target (#524). Off is the minimum, on is the
        /// maximum; the new state is spoken as an answer rather than a
        /// sweep, so two presses are two states and both are heard.
        /// </summary>
        /// <summary>
        /// A switch's name with its state after it ("Slice mute, on"), or null
        /// when the chord is no switch in here. For the key list's rows (#158);
        /// asks and changes nothing, the seed included.
        /// </summary>
        public string? StatedName(Keys k, string name)
        {
            if (!_live) return null;
            if (_def.StatedNameNow != null) return _def.StatedNameNow(k, name);
            var s = _slots.FirstOrDefault(x => InGroup(x) && x.Def.IsToggle && x.Def.ToggleKey == k);
            if (s == null) return null;
            return OnOffName(name, (s.Seeded && !s.Def.Linked ? s.Shadow : s.Def.Read!()) != s.Def.Min);
        }

        /// <summary>"RNNoise, on": a switch's name and its state, as a key list's row says them.</summary>
        public static string OnOffName(string name, bool on) => Lexicon.Get("leader.help.list.name_state",
            ("name", name), ("state", Lexicon.Get(on ? "audio.state.on" : "audio.state.off")));

        private void ToggleSlot(Slot s)
        {
            EnsureSeeded(s);
            if (s.Def.Linked) s.Shadow = s.Def.Read!();
            // Off is Min, on is Max; a seed that clamped to anything else
            // reads as on, so the first press turns it off.
            s.Shadow = s.Shadow == s.Def.Min ? s.Def.Max : s.Def.Min;
            s.Def.Apply!(s.Shadow);
            Touch(s);
            Tracing.TraceLine("ValueSubLayer(" + Tag(s) + "): toggled to " + s.Shadow, TraceLevel.Info);
            // A flip is a question answered now, not a sweep: two presses in
            // a row are two states, and both are heard.
            EmitAnswer(DescribeSelection(s), SubjectOf(s));
        }

        private void SpeakAddressed(Keys mods)
        {
            ShiftSide side = ShiftSide.None;
            if ((mods & Keys.Shift) != 0)
            {
                side = _def.ShiftSideNow?.Invoke() ?? ShiftSide.None;
                if (side == ShiftSide.None || side == ShiftSide.Both)
                {
                    Refuse(_def.WhichShiftHint?.Invoke());
                    return;
                }
            }
            // The addressed target is the one the same Shift would WALK: the
            // walkable (Left/Right, no Ctrl) target on that side.
            var slot = _slots.FirstOrDefault(s => InGroup(s)
                && (s.Def.Axes & ValueLayerAxes.LeftRight) != 0 && !s.Def.Ctrl && s.Def.Shift == side)
                ?? _current;
            if (slot == null)
            {
                Refuse(_def.NoVerbHint?.Invoke());
                return;
            }
            _addressed = slot;
            EnsureSeeded(slot);
            if (slot.Def.Linked) slot.Shadow = slot.Def.Read!();
            EmitAnswer(DescribeSelection(slot), SubjectOf(slot));
        }

        /// <summary>
        /// The selection sentence: the target's own if it has one, else the
        /// verbosity-chosen form — which already names the target ("Compander
        /// 20"), so nothing is prefixed. <see cref="ValueTarget.Name"/> is
        /// for hints, not for this.
        /// </summary>
        private string DescribeSelection(Slot s)
        {
            string core = s.Def.DescribeSelected != null
                ? s.Def.DescribeSelected(s.Shadow)
                : FormOf(s, s.Shadow);
            return core + (s.Def.Note?.Invoke() ?? "");
        }

        /// <summary>
        /// The number, always; the words after it at Chatty. #536: this used
        /// to REPLACE the number with the words at Chatty, so the tier meant
        /// to say more said less — "left" is a twenty-point band, and an
        /// operator who heard it could not tell 15 from 34, nor step back to
        /// where they had been. Noel's ruling, 2026-09-05: "percent is always
        /// better." So the figure is never absent, and Chatty is additive
        /// here as it is everywhere else.
        /// </summary>
        private string FormOf(Slot s, int value)
        {
            string number = s.Def.Number!(value);
            if (s.Def.Words != null && (int)VerbosityNow() >= (int)VerbosityLevel.Chatty)
                return number + ", " + s.Def.Words(value);
            return number;
        }
    }
}
