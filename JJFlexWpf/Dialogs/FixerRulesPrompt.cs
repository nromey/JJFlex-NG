using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace JJFlexWpf.Dialogs;

/// <summary>
/// The Fix tool's yes-or-no before an audio check the transmit rules would
/// refuse, into a dummy load declared at the station (#1307, ruled by Noel
/// 2026-12-11, question J3: "yep so I agree to your recommendations on j3";
/// repair round 5 of junk box batch 31).
/// </summary>
/// <remarks>
/// <para>
/// <b>Asked every run, and never remembered.</b> No "do not ask again" box, no
/// key that skips it, no answer kept for the next run, Run this test again
/// included: the operator is about to transmit somewhere the rules say not to,
/// and the declared load is the only reason that is acceptable, so the
/// question is put each time the load is what makes it so.
/// </para>
/// <para>
/// <b>No is the default</b> and what Escape and closing the window answer, so a
/// stray Enter or a reflexive Escape costs nothing: the check is then refused,
/// not run, with the reason the question showed, said once (repair round 6: a
/// declined question is its own outcome, never a run that is judged again).
/// Only a press of the Yes button answers Yes (<see cref="Decide"/>).
/// </para>
/// <para>
/// Follows <see cref="FixerExitPrompt"/>: the question is a read-only text box
/// so it can be re-read line by line, focus lands in it on open, and Tab
/// reaches the two buttons. Its words are DRAFT, in the Lexicon, for Codex.
/// </para>
/// </remarks>
public sealed class FixerRulesPrompt : JJFlexDialog
{
    /// <summary>What the operator answered.</summary>
    public enum Answer
    {
        /// <summary>Do not transmit. The zero value, the default, and what closing
        /// the prompt by any means but the Yes button answers.</summary>
        No = 0,
        /// <summary>Transmit this one run past the transmit rules.</summary>
        Yes,
    }

    private Answer _pressed = Answer.No;

    /// <summary>
    /// Internal rather than private so the dialog harness can lay it out; the
    /// app asks only through <see cref="Ask"/>.
    /// </summary>
    internal FixerRulesPrompt(string title, string question)
    {
        Title = title;
        Width = 480;
        SizeToContent = SizeToContent.Height;

        var root = new StackPanel { Margin = new Thickness(12) };

        var text = new TextBox
        {
            Text = ScreenReaderText.NormalizeLineBreaks(question ?? ""),
            IsReadOnly = true,
            IsReadOnlyCaretVisible = true,
            TextWrapping = TextWrapping.Wrap,
            AcceptsReturn = true,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            MaxHeight = 220,
        };
        AutomationProperties.SetName(text, Radios.Lexicon.Get("connect.dialog.message_label"));
        root.Children.Add(text);

        var buttons = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };

        Button no = MakeChoice(Radios.Lexicon.Get("audio.fixer.rules_question_no"),
                               Radios.Lexicon.Get("audio.fixer.rules_question_no_help"),
                               Answer.No);
        no.IsDefault = true;
        no.IsCancel = true;
        // IsDefault registers the literal \r character as an access key, and
        // NVDA reads it back as "carriage return". An explicit value preempts
        // the phantom one, as FixerExitPrompt does.
        AutomationProperties.SetAcceleratorKey(no, "Enter");
        buttons.Children.Add(no);

        buttons.Children.Add(MakeChoice(Radios.Lexicon.Get("audio.fixer.rules_question_yes"),
                                        Radios.Lexicon.Get("audio.fixer.rules_question_yes_help"),
                                        Answer.Yes));

        root.Children.Add(buttons);
        Content = root;
    }

    private Button MakeChoice(string label, string help, Answer answer)
    {
        var button = new Button
        {
            Content = label,
            MinWidth = 220,
            Height = 30,
            Margin = new Thickness(0, 0, 0, 8),
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        AutomationProperties.SetName(button, label);
        JJFlexHelp.SetText(button, help);
        button.Click += (_, _) =>
        {
            _pressed = answer;
            CloseWithResult(answer == Answer.Yes);
        };
        return button;
    }

    /// <summary>
    /// What the prompt answered, from how it closed and which button was
    /// pressed: Yes ONLY when the window closed with a true result AND the Yes
    /// button was the one pressed. Escape, the close box, a show that failed,
    /// the No button, or any disagreement between the two answers No.
    /// </summary>
    public static Answer Decide(bool? closedWith, Answer pressed) =>
        closedWith == true && pressed == Answer.Yes ? Answer.Yes : Answer.No;

    /// <summary>Ask, modally. Anything but a press of the Yes button answers No.</summary>
    public static Answer Ask(Window? owner, string title, string question)
    {
        var prompt = new FixerRulesPrompt(title, question);
        if (owner != null) prompt.Owner = owner;
        bool? closedWith = prompt.ShowModalDialog();
        return Decide(closedWith, prompt._pressed);
    }
}
