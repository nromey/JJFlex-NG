#nullable enable

namespace Radios
{
    /// <summary>
    /// What Settings last committed of what the transmit holds read, so a commit asks
    /// the connected radio's holds to look again exactly when that changed (#1161,
    /// design B2 piece 8c; repair round 2, item 11). The baseline is the last commit
    /// that got past every validation, never the live values at the start of the
    /// next attempt: a refused Apply changes nothing here, so a retry is judged
    /// against what was really saved, and a figure change is passed on once.
    /// </summary>
    public sealed class TransmitHoldSettingsLedger
    {
        private string _committed;
        private bool _figures;

        /// <param name="keyAtOpen">The licence settings the holds read, as Settings opened on them.</param>
        public TransmitHoldSettingsLedger(string keyAtOpen) => _committed = keyAtOpen ?? "";

        /// <summary>A 60 m figure of the radio in front of you was saved by this commit.</summary>
        public void FiguresSavedForConnected() => _figures = true;

        /// <summary>
        /// A commit succeeded with <paramref name="keyNow"/> live. Returns why the holds
        /// must look again, or null; the baseline moves to <paramref name="keyNow"/>
        /// either way. With no radio connected nothing is asked: the change applies at
        /// the next connect.
        /// </summary>
        public string? Committed(string keyNow, bool radioConnected)
        {
            bool licence = (keyNow ?? "") != _committed;
            bool figures = _figures;
            _committed = keyNow ?? "";
            _figures = false;
            if (!radioConnected || !(licence || figures)) return null;
            return licence && figures ? "licence and 60 meter figures" : licence ? "licence" : "60 meter figures";
        }
    }
}
