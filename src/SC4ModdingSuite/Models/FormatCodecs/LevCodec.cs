using System;
using System.Collections.Generic;
using System.Text;

namespace SC4ModdingSuite.Models;

/// <summary>
/// Port of Ilive Reader's <c>_lev::DecodeLev</c>/<c>EncodeLev</c> (<c>or_dat/cl_lev.cpp</c>,
/// ENT_LEV - shares Type ID 0x2026960B with LTEXT/WAV/XA, see
/// <see cref="EntryTypeClassifier.IsLtextWavXaType"/>) - a header string, then a
/// <c>#</c>-delimited sequence of tab-separated "table" sections: each section's first
/// row is column titles (tab-separated, CRLF-terminated), each following row is that
/// many tab-separated values (one column each), until the next <c>#</c> or the end of the
/// content.
///
/// <para>
/// Confidence: <b>probable</b>. Follows the reference source above. Recognising a LEV was checked
/// on the 71 of the game's Sound.dat; decoding them was not.
/// SAVE is off if it would change an unedited entry (see <see cref="LosslessSave"/>).
/// </para>
/// </summary>
public static class LevCodec
{
    public sealed record LevColumn(string Title, List<string> Values);
    public sealed record LevSection(List<LevColumn> Columns);
    public sealed record LevData(string Header, List<LevSection> Sections);

    private static readonly Encoding Latin1 = Encoding.Latin1;

    /// <summary>
    /// Loose, content-based check for whether <paramref name="bytes"/> is LEV-shaped -
    /// used to distinguish it from the other formats sharing Type ID 0x2026960B (LTEXT's
    /// own binary layout, RIFF/WAVE, or an unsupported XA codec): LEV content always has a
    /// table (see <see cref="HasTable"/>), and (being a plain-text tabular format) is otherwise
    /// printable/CRLF/TAB text throughout.
    /// </summary>
    public static bool LooksLikeLev(byte[]? bytes)
    {
        if (bytes is null || !HasTable(bytes))
        {
            return false;
        }

        foreach (var b in bytes)
        {
            var isPrintable = b is >= 0x20 and < 0x7F;
            var isTextControl = b is (byte)'\r' or (byte)'\n' or (byte)'\t';
            if (!isPrintable && !isTextControl)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Whether a line starts with the '#' section marker, as in a LEV table.
    ///
    /// <para>
    /// A '#' alone is not enough: LTEXTs without a header use it for variables, as in "#city#"
    /// (see <see cref="EntryTypeClassifier.TryDecodeAsHeaderlessText"/>). So the marker must be
    /// followed by a tab, or come after the "version 7" of the game's own tables. All 71 LEVs of
    /// the game's Sound.dat start with it, and one of them uses spaces, not tabs.
    /// </para>
    /// </summary>
    public static bool HasTable(ReadOnlySpan<byte> bytes) =>
        bytes.StartsWith("#\t"u8) || bytes.IndexOf("\n#\t"u8) >= 0
        || (bytes.StartsWith("version 7"u8) && bytes.IndexOf("\n#"u8) >= 0);

    public static bool TryDecode(byte[] input, out LevData data)
    {
        data = new LevData(string.Empty, new List<LevSection>());

        var content = Latin1.GetString(input);
        var hashIndex = content.IndexOf('#');
        if (hashIndex == -1)
        {
            return false;
        }

        var header = content[..hashIndex];
        // DecodeLev's own boundary (everything up to "#") includes the trailing "\r\n" that
        // precedes it, and EncodeLev unconditionally re-adds its own "\r\n" before "#" -
        // decoding a file and re-encoding it (with no edits) would double that CRLF, then
        // double again next time. Stripping the trailing CRLF here (Encode below always
        // adds back exactly one) avoids that drift.
        if (header.EndsWith("\r\n", StringComparison.Ordinal))
        {
            header = header[..^2];
        }
        else if (header.EndsWith('\n'))
        {
            header = header[..^1];
        }

        var rest = content[(hashIndex + 1)..];
        var sections = new List<LevSection>();

        while (rest.Length > 0)
        {
            var nextHash = rest.IndexOf('#');
            var lineBlock = nextHash == -1 ? rest : rest[..nextHash];
            rest = nextHash == -1 ? string.Empty : rest[(nextHash + 1)..];

            sections.Add(DecodeSection(lineBlock));
        }

        data = new LevData(header, sections);
        return true;
    }

    /// <summary>One "#" section: a row of column titles, then rows of values, all tab-separated.</summary>
    private static LevSection DecodeSection(string lineBlock)
    {
        var section = new LevSection(new List<LevColumn>());
        var isTitle = true;
        var length = lineBlock.Length;

        var i = 0;
        if (length > 0 && lineBlock[0] == '\t')
        {
            i = 1; // skip the leading tab, matching DecodeLev exactly
        }

        var col = 0;
        var prev = i;
        for (; i < length; i++)
        {
            var c = lineBlock[i];
            if (c != '\t' && c != '\r')
            {
                continue;
            }

            var token = lineBlock.Substring(prev, i - prev);
            prev = i + 1;

            if (isTitle)
            {
                section.Columns.Add(new LevColumn(token, new List<string>()));
            }
            else
            {
                AddValue(section, col, token);
            }

            col++;

            if (c == '\r')
            {
                isTitle = false;
                col = 0;
                prev = StartOfNextRow(lineBlock, i);
                i = prev - 1; // the for-loop's own i++ will land back on `prev`
            }
        }

        return section;
    }

    /// <summary>Adds a value to a column; a row longer than the title row gets untitled columns.</summary>
    private static void AddValue(LevSection section, int column, string value)
    {
        while (column >= section.Columns.Count)
        {
            section.Columns.Add(new LevColumn(string.Empty, new List<string>()));
        }

        section.Columns[column].Values.Add(value);
    }

    /// <summary>Past the "\r" at <paramref name="lineEnd"/>, and a following "\n" and tab.</summary>
    private static int StartOfNextRow(string text, int lineEnd)
    {
        var next = lineEnd + 1;
        if (next < text.Length && text[next] == '\n')
        {
            next++;
        }

        if (next < text.Length && text[next] == '\t')
        {
            next++;
        }

        return next;
    }

    public static byte[] Encode(LevData data)
    {
        const string tab = "\t";
        const string crlf = "\r\n";

        var lev = new StringBuilder();
        lev.Append(data.Header).Append(crlf).Append('#');

        for (var s = 0; s < data.Sections.Count; s++)
        {
            var section = data.Sections[s];
            var rowCount = 0;

            foreach (var column in section.Columns)
            {
                lev.Append(tab).Append(column.Title);
                rowCount = Math.Max(rowCount, column.Values.Count);
            }

            lev.Append(crlf);

            for (var row = 0; row < rowCount; row++)
            {
                foreach (var column in section.Columns)
                {
                    if (row < column.Values.Count)
                    {
                        lev.Append(tab).Append(column.Values[row]);
                    }
                }

                lev.Append(crlf);
            }

            if (s < data.Sections.Count - 1)
            {
                // Ilive Reader's own EncodeLev appends "\r\n#\t" here (a section boundary
                // CRLF+'#', plus an extra leading tab), but the next section's own
                // column-title loop then appends its own "\t"+title for the first column -
                // producing a double tab at the start of every section after the first.
                // DecodeLev only skips one leading tab, so the second becomes a spurious
                // empty first column that misaligns every later column's data. Only the
                // leading tab here is dropped; the following section's own title loop still
                // supplies its own, so the boundary ends up with exactly one tab, matching
                // the first section's own leading tab.
                lev.Append('#');
            }
        }

        return Latin1.GetBytes(lev.ToString());
    }
}
