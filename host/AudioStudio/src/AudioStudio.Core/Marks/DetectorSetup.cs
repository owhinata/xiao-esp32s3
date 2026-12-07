// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using AudioStudio.Core.Model;

namespace AudioStudio.Core.Marks;

/// <summary>
/// The text of a <c>setup</c> row: what produced the indications from that
/// row on, as one line of space-separated <c>key=value</c> fields in this
/// order:
/// <c>model=&lt;file name|-&gt; spike_filter=&lt;on|off&gt; mains=&lt;Hz&gt; form=&lt;h250|h100m3&gt;</c>,
/// for example <c>model=m4-0038.npz spike_filter=on mains=50 form=h250</c>.
/// <c>model</c> is the file name of the model loaded (no directory), <c>-</c>
/// when none is; in it '%', '=', white space and control characters are
/// written as %XX of their UTF-8 bytes, so a value never holds a space.
/// <c>spike_filter</c> is the switch before the M4 detector and <c>mains</c>
/// the mains frequency the filter follows, written also while it is off.
/// <c>form</c> is the form the M4 detector runs in (<see cref="M4Form.Name"/>),
/// written also when the model is not the M4 detector; a row without it,
/// written before there were forms, means <see cref="M4Form.H250"/>.
/// </summary>
public static class DetectorSetup
{
    private const string FormKey = "form=";
    private const string ModelKey = "model=";

    public static string Format(string? modelPath, bool spikeFilter, double mainsHz, M4Form form) =>
        string.Create(CultureInfo.InvariantCulture,
            $"model={(modelPath is null ? "-" : Escape(Path.GetFileName(modelPath)))} spike_filter={(spikeFilter ? "on" : "off")} mains={mainsHz:0.##} {FormKey}{form.Name}");

    /// <summary>
    /// The form the M4 detector ran in by a setup row's text; null when the
    /// row's model is not an M4 detector (<c>.npz</c>) or names a form this
    /// application does not know.
    /// </summary>
    public static M4Form? FormOf(string setup)
    {
        string[] fields = setup.Split(' ');
        string? model = fields.FirstOrDefault(f => f.StartsWith(ModelKey, StringComparison.Ordinal));
        if (model is null || !model.EndsWith(".npz", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }
        string? form = fields.FirstOrDefault(f => f.StartsWith(FormKey, StringComparison.Ordinal));
        return form is null ? M4Form.H250 : M4Form.ByName(form[FormKey.Length..]);
    }

    private static string Escape(string name)
    {
        StringBuilder text = new();
        Span<byte> bytes = stackalloc byte[4];
        foreach (Rune r in name.EnumerateRunes())
        {
            if (r.Value == '%' || r.Value == '=' || Rune.IsWhiteSpace(r) || Rune.IsControl(r))
            {
                int n = r.EncodeToUtf8(bytes);
                foreach (byte b in bytes[..n])
                {
                    text.Append('%').Append(b.ToString("X2", CultureInfo.InvariantCulture));
                }
            }
            else
            {
                text.Append(r.ToString());
            }
        }
        return text.ToString();
    }
}
