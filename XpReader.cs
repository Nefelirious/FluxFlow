namespace FluxFlow;

/// <summary>
/// Reads the "EXP 239582 / 417730" line of Everveil's HUD (bottom left, under the HP and stamina bars)
/// from a small grayscale picture of that line. It only looks at pixels on the screen; it never touches the game.
///
/// How it works: the line is bright text on a black strip, in one fixed font. The picture is cut into pieces
/// (runs of bright columns): the word "EXP" comes out as one piece because its letters touch, then one piece per
/// digit, and one for the "/". Each piece is shrunk to a small grid and compared with stored templates
/// (the word, 0-9 and "/", made from real screenshots, see XpTemplates.cs). The best match wins. If anything about
/// the result looks wrong (not the shape "EXP number / number"), it returns false rather than guess.
/// </summary>
static class XpReader
{
    /// <summary>Everything below is measured for a game window of 2560x1440; other sizes are scaled to that first.</summary>
    public const int RefWidth = 2560;
    public const int RefHeight = 1440;

    /// <summary>Where the "EXP ... / ..." line sits in a 2560x1440 window: x, y, width, height.</summary>
    public static readonly Rectangle RoiRef = new(166, 1393, 172, 24);

    const int Threshold = 100;   // brightness (0-255) above which a pixel counts as text
    const int GridCols = 8;      // every character is shrunk/stretched to 8 columns...
    const int GridRows = 16;     // ...and 16 rows before it is compared
    const int RowsAbove = 3;     // rows above the top of the word "EXP" that still belong to the line ("/" starts 1 above)
    const float WidthWeight = 0.05f;

    // At the size the templates were made for, every character matches its template almost exactly (distance ~0).
    // A larger distance means this is not the picture we were made for, so it is better to read nothing than to guess.
    const float MaxGlyphDistance = 3.0f;

    /// <summary>One cut-out character: where it is and its shrunk-down picture.</summary>
    internal readonly record struct Glyph(int X0, int X1, float[] Features)
    {
        public int Width => X1 - X0 + 1;
    }

    /// <summary>
    /// Reads the current and maximum XP. <paramref name="lum"/> is the grayscale picture of the line
    /// (width x height, one byte per pixel, at the 2560x1440 scale, normally <see cref="RoiRef"/> in size).
    /// </summary>
    public static bool TryParse(byte[] lum, int width, int height, out long current, out long max)
    {
        current = 0;
        max = 0;

        List<Glyph>? glyphs = Cut(lum, width, height);
        if (glyphs == null) return false;

        var text = new System.Text.StringBuilder(glyphs.Count);
        foreach (Glyph glyph in glyphs)
        {
            text.Append(Classify(glyph, out float distance));
            if (distance > MaxGlyphDistance) return false;
        }

        // Exactly: the word EXP (template letter 'L'), then digits, then "/", then digits.
        string line = text.ToString();
        if (line.Length < 4 || line[0] != 'L' || line.IndexOf('L', 1) >= 0) return false;

        int slash = line.IndexOf('/');
        if (slash < 2 || slash != line.LastIndexOf('/')) return false;

        string left = line.Substring(1, slash - 1);
        string right = line.Substring(slash + 1);
        if (left.Length is < 1 or > 12 || right.Length is < 1 or > 12) return false;
        if (!left.All(char.IsAsciiDigit) || !right.All(char.IsAsciiDigit)) return false;

        current = long.Parse(left);
        max = long.Parse(right);
        return max > 0 && current <= max;
    }

    // ------------------------------------------------------------------ cutting the line into characters

    /// <summary>Cuts the picture into characters. Returns null if there is no plausible line of text in it.</summary>
    internal static List<Glyph>? Cut(byte[] lum, int width, int height)
    {
        if (width < 40 || height < 12 || lum.Length < width * height) return null;

        // A column is "inked" if any pixel in it is bright. Runs of inked columns are the characters.
        var runs = new List<(int X0, int X1)>();
        int start = -1;
        for (int x = 0; x <= width; x++)
        {
            bool inked = false;
            if (x < width)
            {
                for (int y = 0; y < height; y++)
                {
                    if (lum[y * width + x] >= Threshold) { inked = true; break; }
                }
            }

            if (inked && start < 0) start = x;
            else if (!inked && start >= 0)
            {
                runs.Add((start, x - 1));
                start = -1;
            }
        }

        // The word + at least one digit + "/" + at least one digit = 4 pieces; the real line has about 14.
        if (runs.Count < 4 || runs.Count > 24) return null;

        // The first piece is the word "EXP". Its top row tells us where the line sits vertically,
        // so a picture that is a few pixels off still lines up with the templates.
        int eTop = FirstBrightRow(lum, width, height, runs[0].X0, runs[0].X1);
        if (eTop < 0) return null;
        int rowStart = Math.Max(0, eTop - RowsAbove);

        var glyphs = new List<Glyph>(runs.Count);
        for (int i = 0; i < runs.Count; i++)
        {
            var (x0, x1) = runs[i];
            int pieceWidth = x1 - x0 + 1;
            if (pieceWidth > (i == 0 ? 40 : 14)) return null;   // far too wide for what it should be: not our text
            glyphs.Add(new Glyph(x0, x1, Shrink(lum, width, height, x0, x1, rowStart)));
        }
        return glyphs;
    }

    static int FirstBrightRow(byte[] lum, int width, int height, int x0, int x1)
    {
        for (int y = 0; y < height; y++)
        {
            for (int x = x0; x <= x1; x++)
            {
                if (lum[y * width + x] >= Threshold) return y;
            }
        }
        return -1;
    }

    /// <summary>Shrinks one character to GridCols x GridRows by averaging (columns are stretched to a fixed count).</summary>
    static float[] Shrink(byte[] lum, int width, int height, int x0, int x1, int rowStart)
    {
        int glyphWidth = x1 - x0 + 1;
        var grid = new float[GridCols * GridRows];

        for (int gc = 0; gc < GridCols; gc++)
        {
            // The slice of source columns that this grid column covers, as fractions of a pixel.
            double from = x0 + gc * (double)glyphWidth / GridCols;
            double to = x0 + (gc + 1) * (double)glyphWidth / GridCols;

            for (int gr = 0; gr < GridRows; gr++)
            {
                int y = rowStart + gr;
                if (y >= height) continue;

                double sum = 0, weight = 0;
                for (int x = (int)Math.Floor(from); x < Math.Ceiling(to) && x < width; x++)
                {
                    double overlap = Math.Min(x + 1, to) - Math.Max(x, from);
                    if (overlap <= 0) continue;
                    sum += overlap * lum[y * width + x];
                    weight += overlap;
                }
                grid[gr * GridCols + gc] = weight > 0 ? (float)(sum / weight / 255.0) : 0f;
            }
        }
        return grid;
    }

    // ------------------------------------------------------------------ recognising a character

    /// <summary>The template character that looks most like this glyph; <paramref name="distance"/> says how good the match is.</summary>
    internal static char Classify(Glyph glyph, out float distance)
    {
        char best = '?';
        float bestDistance = float.MaxValue;

        foreach (XpTemplates.Template template in XpTemplates.All)
        {
            float d = 0;
            for (int i = 0; i < glyph.Features.Length; i++)
            {
                float diff = glyph.Features[i] - template.Features[i];
                d += diff * diff;
            }
            float widthDiff = glyph.Width - template.Width;
            d += WidthWeight * widthDiff * widthDiff;

            if (d < bestDistance)
            {
                bestDistance = d;
                best = template.Char;
            }
        }

        distance = bestDistance;
        return best;
    }

    // ------------------------------------------------------------------ for building the templates (used by the tests)

    internal static int GridSize => GridCols * GridRows;
}
