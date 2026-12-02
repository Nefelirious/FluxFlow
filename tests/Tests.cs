using FluxFlow;

namespace FluxFlow.Tests;

static class T
{
    public static int Pass, Fail;
    public static void Check(bool ok, string name, string detail = "")
    {
        if (ok) { Pass++; Console.WriteLine("  ok    " + name + (Environment.GetEnvironmentVariable("SHOW") == "1" && detail.Length > 0 ? "   -> " + detail : "")); }
        else { Fail++; Console.WriteLine("  FAIL  " + name + (detail.Length > 0 ? "   -> " + detail : "")); }
    }
    public static void Near(double got, double want, double tol, string name) =>
        Check(Math.Abs(got - want) <= tol, name, $"got {got:0.##}, want {want:0.##} +-{tol}");
    public static double Hyp(double a, double b) => Math.Sqrt(a * a + b * b);
    public static double AngDiff(double a, double b) { double d = (a - b) % 360; if (d > 180) d -= 360; if (d < -180) d += 360; return d; }

    /// <summary>
    /// A test needs a picture from the game that this copy doesn't have. The game screenshots are kept out of the
    /// public repository; tests that need them are cut short (and counted) instead of failing.
    /// </summary>
    sealed class NoPicture(string name) : Exception($"game picture {name} is not in this copy") { }
    static int Skipped;

    /// <summary>Loads a test picture (tests/data/NAME.raw.gz: width, height, then B G R A pixels).</summary>
    public static PixFrame Load(string name)
    {
        string path = Path.Combine(AppContext.BaseDirectory, "data", name + ".raw.gz");
        if (!File.Exists(path)) throw new NoPicture(name);
        using var gz = new System.IO.Compression.GZipStream(File.OpenRead(path), System.IO.Compression.CompressionMode.Decompress);
        using var mem = new MemoryStream();
        gz.CopyTo(mem);
        byte[] raw = mem.ToArray();
        int w = BitConverter.ToInt32(raw, 0), h = BitConverter.ToInt32(raw, 4);
        return new PixFrame(w, h, raw.AsSpan(8).ToArray());
    }

    static int Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "fixtures")
        {
            string dir = args.Length > 1 ? args[1] : "fixtures";
            UiFixtures.Write(dir);
            Console.WriteLine("wrote init.json, idle.json, busy.json, paused.json, many.json to " + dir);
            return 0;
        }
        string only = args.Length > 0 ? args[0] : "";
        foreach (var (name, fn) in new (string, Action)[] {
            ("minimap", MinimapTests),
            ("mobs", MobTests),
            ("crop", CropTests),
            ("lava", LavaTests),
            ("charged", ChargedTests),
            ("hotbar", HotbarTests),
            ("scaled", ScaledTests),
            ("route", RouteTests.Run),
            ("brain", BrainTests.Run),
            ("xp", XpTests.Run),
            ("routes", RouteStoreTests.Run),
            ("report", ReportTests.Run),
            ("rejoin", RejoinTests.Run),
            ("presence", PresenceTests.Run),
            ("update", UpdateTests.Run),
            ("smart", MobBookTests.Run),
            ("guard", GuardTests.Run),
            ("settings", SettingsTests.Run),
            ("keys", KeyNamesTests.Run),
            ("schema", SchemaTests.Run),
            ("protocol", UiProtocolTests.Run),
            ("webhost", WebHostTests.Run),
        })
        {
            if (only != "" && only != name) continue;
            Console.WriteLine("[" + name + "]");
            try { fn(); }
            catch (NoPicture e) { Skipped++; Console.WriteLine("  skip  the rest of this group: " + e.Message + " (the game screenshots stay out of the public repository)"); }
            catch (Exception e) { Fail++; Console.WriteLine("  FAIL  exception: " + e.GetType().Name + ": " + e.Message + "\n" + e.StackTrace); }
        }
        Console.WriteLine($"\n{Pass} passed, {Fail} failed" + (Skipped > 0 ? $" ({Skipped} group(s) cut short: no game pictures)" : ""));
        return Fail == 0 ? 0 : 1;
    }

    // ------------------------------------------------------------------------------------------------ minimap
    static void MinimapTests()
    {
        Rectangle r = MinimapReader.ClientRoi(new Size(2560, 1440));
        Check(r == new Rectangle(2245, 30, 286, 286), "ROI for 2560x1440 is where the minimap sits", r.ToString());
        Check(MinimapReader.ClientRoi(new Size(1280, 720)) == new Rectangle(1123, 15, 143, 143), "ROI scales with the window height and stays on the right edge");

        // s4 / s6: real in-game pictures (2560x1440). Pins measured by hand: red dot centres inside the ROI.
        var s4 = Load("s4").Crop(2245, 30, 286, 286);
        var st = MinimapReader.Read(s4);
        Check(st != null, "s4: minimap is read");
        if (st != null)
        {
            Check(st.Pins.Count == 4, "s4: finds exactly the 4 marker pins (not the corner gems, Warden's Gate or the arrow)", "found " + st.Pins.Count);
            var want = new[] { new PointF(144.5f, 58.3f), new PointF(258.0f, 78.2f), new PointF(131.5f, 135.3f), new PointF(239.5f, 146.8f) };
            foreach (var w in want)
            {
                // pins are reported as the tip of the pin (a little below the red dot)
                bool found = st.Pins.Any(p => Math.Abs(p.X - w.X) <= 1.0 && Math.Abs(p.Y - (w.Y + MinimapReader.PinTipDy)) <= 1.0);
                Check(found, $"s4: pin near dot ({w.X},{w.Y}) found");
            }
            Near(T.AngDiff(st.HeadingDeg, 229), 0, 12, "s4: heading about 229 deg (arrow points down-left)");
        }

        var s6 = Load("s6").Crop(2245, 30, 286, 286);
        var st6 = MinimapReader.Read(s6);
        Check(st6 != null, "s6: minimap is read");
        if (st6 != null)
        {
            Check(st6.Pins.Count == 4, "s6: finds exactly the 4 marker pins", "found " + st6.Pins.Count);
            Near(T.AngDiff(st6.HeadingDeg, 258), 0, 12, "s6: heading about 258 deg");
            // same markers, player moved: the pin pattern must be the same shape as in s4 (north-up map)
            if (st != null && st.Pins.Count == 4 && st6.Pins.Count == 4)
            {
                var a = st.Pins.OrderBy(p => p.X).ThenBy(p => p.Y).ToList();
                var b = st6.Pins.OrderBy(p => p.X).ThenBy(p => p.Y).ToList();
                // distances between pin 0 and the others should match to a pixel or two
                double worst = 0;
                var sa = st.Pins.Select(p => new PointF(p.X - st.Pins[0].X, p.Y - st.Pins[0].Y)).ToList();
                // match by pairwise distance sets
                var da = new List<double>(); var db = new List<double>();
                for (int i = 0; i < 4; i++) for (int j = i + 1; j < 4; j++)
                {
                    da.Add(Hyp(st.Pins[i].X - st.Pins[j].X, st.Pins[i].Y - st.Pins[j].Y));
                    db.Add(Hyp(st6.Pins[i].X - st6.Pins[j].X, st6.Pins[i].Y - st6.Pins[j].Y));
                }
                da.Sort(); db.Sort();
                for (int i = 0; i < da.Count; i++) worst = Math.Max(worst, Math.Abs(da[i] - db[i]));
                Check(worst < 2.0, "s4 and s6 show the same pin pattern (map is north-up)", "worst pair distance difference " + worst.ToString("0.0"));
            }
        }

        // m1 / m2: crops made by hand of the minimap with the arrow up (m1) and left (m2); the player is at the
        // arrow pivot, which is 3.9 px ahead of the arrow's red centre, so use that as "centre".
        var m1 = Load("m1");
        var s1 = MinimapReader.Read(m1, new PointF(145.9f, 148.6f));
        Check(s1 != null && Math.Abs(T.AngDiff(s1.HeadingDeg, 0)) <= 12, "m1: arrow up reads about 0 deg", s1 == null ? "null" : s1.HeadingDeg.ToString("0.0"));
        Check(s1 != null && s1.Pins.Count == 4, "m1: finds the 4 marker pins", s1 == null ? "null" : s1.Pins.Count.ToString());
        var m2 = Load("m2");
        var s2 = MinimapReader.Read(m2, new PointF(146.6f, 144.5f));
        Check(s2 != null && Math.Abs(T.AngDiff(s2.HeadingDeg, 270)) <= 12, "m2: arrow left reads about 270 deg", s2 == null ? "null" : s2.HeadingDeg.ToString("0.0"));

        // nothing to read
        Check(MinimapReader.Read(new PixFrame(286, 286)) == null, "blank picture gives no reading");
    }

    // ------------------------------------------------------------------------------------------------ other window sizes
    // INFORMATION ONLY (not pass/fail): the readers are measured for 2560x1440. This shows what happens with the same picture
    // shrunk by a plain resize (the game's own rendering at that size would differ). Other sizes are not verified.
    static void ScaledTests()
    {
        foreach (var (name, size) in new[] { ("s4_1080", new Size(1920, 1080)), ("s4_720", new Size(1280, 720)) })
        {
            var shot = Load("s4").Resize(size.Width, size.Height);
            var client = new Size(shot.W, shot.H);
            Rectangle roi = MinimapReader.ClientRoi(client);
            var mm = shot.Crop(roi.X, roi.Y, roi.Width, roi.Height).Resize(286, 286);
            var st = MinimapReader.Read(mm);
            bool mapOk = st != null && st.Pins.Count == 4 && Math.Abs(AngDiff(st.HeadingDeg, 229)) <= 20;
            Console.WriteLine($"  info  {name}: minimap {(mapOk ? "reads" : "is NOT read")} after a plain resize ({(st == null ? "arrow not found" : $"pins {st.Pins.Count} heading {st.HeadingDeg:0}")})");

            double s = shot.H / 1440.0;
            int y0 = (int)Math.Round(120 * s), h = (int)Math.Round(1160 * s);
            var band = shot.Crop(0, y0, shot.W, Math.Min(h, shot.H - y0)).Resize(2560, 1160);
            var bars = MobFinder.Find(band);
            Console.WriteLine($"  info  {name}: {bars.Count} of 4 monster bars found after a plain resize");
        }
    }

    // ------------------------------------------------------------------------------------------------ cropping pictures
    static void CropTests()
    {
        // The old Crop, one pixel at a time: what the new one must give, byte for byte (black, all zero, outside the picture).
        static PixFrame OldCrop(PixFrame src, int x0, int y0, int w, int h)
        {
            var res = new PixFrame(w, h);
            for (int y = 0; y < h; y++)
            {
                int sy = y0 + y;
                if (sy < 0 || sy >= src.H) continue;
                for (int x = 0; x < w; x++)
                {
                    int sx = x0 + x;
                    if (sx < 0 || sx >= src.W) continue;
                    Buffer.BlockCopy(src.Bgra, (sy * src.W + sx) * 4, res.Bgra, (y * w + x) * 4, 4);
                }
            }
            return res;
        }

        var pic = Load("pg4");   // 2560x1441
        var rects = new List<(int X, int Y, int W, int H)> {
            (0, 0, 2560, 1441), (0, 120, 2560, 1161), (0, 0, 2560, 1160), (2245, 30, 286, 286), (960, 80, 640, 160),
            (-10, -5, 50, 40), (2540, 1430, 60, 30), (-20, 100, 2600, 10), (100, -30, 10, 1500), (-5, -5, 2570, 1451),
            (3000, 0, 10, 10), (0, 2000, 10, 10), (-50, -50, 10, 10), (2560, 1441, 5, 5), (5, 5, 1, 1), (0, 0, 0, 0) };
        var rng = new Random(5);
        for (int i = 0; i < 300; i++) rects.Add((rng.Next(-300, 2700), rng.Next(-300, 1600), rng.Next(1, 400), rng.Next(1, 400)));
        var wrong = new List<string>();
        foreach (var r in rects)
        {
            PixFrame got = pic.Crop(r.X, r.Y, r.W, r.H), want = OldCrop(pic, r.X, r.Y, r.W, r.H);
            if (got.W != want.W || got.H != want.H || !got.Bgra.AsSpan().SequenceEqual(want.Bgra)) wrong.Add($"({r.X},{r.Y} {r.W}x{r.H})");
        }
        Check(wrong.Count == 0, $"Crop gives exactly the old pixel-by-pixel result ({rects.Count} rectangles, some partly or all outside)",
            string.Join(" ", wrong.Take(8)));

        // Hunting looks every 160 ms: bringing the band of a 2560x1440 or 2560x1441 window to the 2560x1160 scale (nothing to
        // do, or a crop) must be quick. Best of 10 tries, so a busy moment of the PC does not count.
        foreach (int h in new[] { 1160, 1161 })
        {
            PixFrame band = pic.Crop(0, 120, 2560, h);
            MobFinder.BandToRef(band);
            double best = double.MaxValue;
            for (int i = 0; i < 10; i++)
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                PixFrame done = MobFinder.BandToRef(band);
                best = Math.Min(best, sw.Elapsed.TotalMilliseconds);
                if (done.W != 2560 || done.H != MobFinder.BandHeight) best = double.MaxValue;
            }
            Console.WriteLine($"  info  bringing a 2560x{h} band to 2560x1160: {best:0.0} ms");
            Check(best < 5, $"the monster band of a 2560x{h + 280} window is ready in a few ms (not 20-30)", $"{best:0.0} ms");
        }
    }

    // ------------------------------------------------------------------------------------------------ charged monsters
    /// <summary>
    /// Draws a monster bar like the game's (131 px wide, lines 14 px apart, red fill between). A "charged" monster (a
    /// mutation) has steel-blue frame lines instead of orange ones; the colours are measured from the tester's pictures.
    /// </summary>
    static void DrawBar(PixFrame f, int x0, int top, bool charged, double hp = 1.0)
    {
        (int r, int g, int b) line = charged ? (56, 94, 123) : (97, 25, 0), bottom = charged ? (53, 92, 119) : (86, 23, 0);
        for (int x = x0; x < x0 + 131; x++)
        {
            f.Set(x, top, line.r, line.g, line.b);
            f.Set(x, top + 1, 121, 37, 31);
            bool filled = x < x0 + 131 * hp;
            for (int y = top + 2; y <= top + 12; y++)
            {
                int red = 132 - (y - top - 2) * 4;   // brighter at the top, as in the game
                if (filled) f.Set(x, y, red, 12, 12); else f.Set(x, y, 30, 4, 4);
            }
            f.Set(x, top + 13, charged ? 44 : 69, charged ? 50 : 5, charged ? 66 : 0);
            f.Set(x, top + 14, bottom.r, bottom.g, bottom.b);
        }
    }

    static void ChargedTests()
    {
        // pretend pictures (these run everywhere)
        var f = new PixFrame(900, 300);
        DrawBar(f, 100, 100, charged: true);
        DrawBar(f, 500, 120, charged: false, hp: 0.5);
        var bars = MobFinder.Find(f);
        string got = string.Join(" ", bars.Select(b => $"({b.CenterX:0},{b.TopY:0} hp {b.Hp:0.00})"));
        Check(bars.Any(b => Math.Abs(b.CenterX - 165) <= 4 && Math.Abs(b.TopY - 100) <= 2 && b.Hp >= 0.95),
            "a charged monster's bar (blue frame lines) is found", got);
        Check(bars.Any(b => Math.Abs(b.CenterX - 565) <= 4 && Math.Abs(b.TopY - 120) <= 2 && Math.Abs(b.Hp - 0.5) <= 0.06),
            "a normal bar next to it is still found, with its health", got);
        Check(bars.Count == 2, "nothing else is found", got);

        // the cyan glow under a charged monster, and blue lines with no red between them, are not bars
        var glow = new PixFrame(600, 200);
        for (int y = 40; y < 120; y++) for (int x = 60; x < 420; x++) glow.Set(x, y, 70, 190, 205);
        for (int x = 100; x < 231; x++) { glow.Set(x, 150, 56, 94, 123); glow.Set(x, 164, 53, 92, 119); }
        Check(MobFinder.Find(glow).Count == 0, "the cyan glow and empty blue lines are not taken for bars",
            MobFinder.Find(glow).Count.ToString());

        // the tester's pictures of charged monsters (kept out of the public repository)
        var ch1 = MobFinder.Find(Load("ch1"));
        Check(ch1.Count == 2 && ch1.Any(b => Math.Abs(b.CenterX - 177) <= 6 && Math.Abs(b.TopY - 102) <= 2)
            && ch1.Any(b => Math.Abs(b.CenterX - 521.5f) <= 6 && Math.Abs(b.TopY - 100) <= 2),
            "ch1: both Charged Imps are found", string.Join(" ", ch1.Select(b => $"({b.CenterX:0},{b.TopY:0})")));
        var ch2 = MobFinder.Find(Load("ch2"));
        Check(ch2.Count == 1 && Math.Abs(ch2[0].CenterX - 237.5f) <= 6 && Math.Abs(ch2[0].TopY - 92) <= 2,
            "ch2: the Charged Hellhound is found", string.Join(" ", ch2.Select(b => $"({b.CenterX:0},{b.TopY:0})")));
        var ch3 = MobFinder.Find(Load("ch3"));
        Check(ch3.Count == 1 && Math.Abs(ch3[0].CenterX - 230.5f) <= 6 && Math.Abs(ch3[0].TopY - 85) <= 2,
            "ch3: the Charged Damned Knight is found", string.Join(" ", ch3.Select(b => $"({b.CenterX:0},{b.TopY:0})")));
        // F9 picture of 28.11 10:05: a Charged Damned Knight near cyan light on the ground; its frame lines are a brighter
        // cyan (83,151,168: green 90% of blue) and it was not found
        var ch4 = MobFinder.Find(Load("ch4"));
        Check(ch4.Count == 1 && Math.Abs(ch4[0].CenterX - 227.5f) <= 6 && Math.Abs(ch4[0].TopY - 121) <= 2,
            "ch4: the Charged Damned Knight in cyan light is found", string.Join(" ", ch4.Select(b => $"({b.CenterX:0},{b.TopY:0})")));
    }

    // ------------------------------------------------------------------------------------------------ hotbar (weapon in hand)
    static void HotbarTests()
    {
        // The hotbar strip of F9 pictures (Hotbar.Area at the 1440 scale): the slot in hand has a bright gold frame.
        foreach (var (name, what) in new[] { ("hb1", "3 slots, 28.11 03:41"), ("hb2", "4 slots, 10:05"), ("hb3", "4 slots, 12:08") })
        {
            var hand = Hotbar.FirstSlot(Load(name));
            Check(hand == Hotbar.Hand.InHand, $"{name}: the weapon (slot 1) is in hand ({what})", hand.ToString());
        }
        // the 12:08 strip with slot 1's frame made as dim as the others: put away
        var away = Hotbar.FirstSlot(Load("hb4"));
        Check(away == Hotbar.Hand.NotInHand, "hb4: slot 1 as dim as the others: the weapon is put away", away.ToString());
        // 30.11, The Burning Sands (F9): sand is gold-coloured too. Put away for real (press 1, F9), and in hand again.
        var hb6 = Hotbar.FirstSlot(Load("hb6"));
        Check(hb6 == Hotbar.Hand.NotInHand, "hb6: sand behind the hotbar, weapon put away for real", hb6.ToString());
        var hb7 = Hotbar.FirstSlot(Load("hb7"));
        Check(hb7 == Hotbar.Hand.InHand, "hb7: sand behind the hotbar and the skill row above it, weapon in hand", hb7.ToString());
        // boss picture: sand rows above the slots look like two short gold lines; the weapon is in hand
        // (it said 'put away' there, which would have pressed 1 and put the weapon away)
        var hb8 = Hotbar.FirstSlot(Load("hb8"));
        Check(hb8 == Hotbar.Hand.InHand, "hb8: gold sand lines above the slots are not taken for the hotbar; weapon in hand", hb8.ToString());
        // for the F9 text: how many slots and how bright slot 1's frame is next to the others
        Hotbar.FirstSlot(Load("hb7"), out int hb7Slots, out double hb7Ratio);
        Check(hb7Slots == 4 && hb7Ratio > 1.4 && hb7Ratio < 1.7, "hb7: 4 slots, slot 1 about 1.5 times as bright", $"{hb7Slots} slots, {hb7Ratio:0.00}");
        Hotbar.FirstSlot(Load("hb6"), out int hb6Slots, out double hb6Ratio);
        Check(hb6Slots == 4 && Math.Abs(hb6Ratio - 1) < 0.05, "hb6: 4 slots, slot 1 as bright as the others", $"{hb6Slots} slots, {hb6Ratio:0.00}");
        // the same sand lines alone (slots covered): not known, never 'put away'
        var sandOnly = Load("hb8");
        for (int y = 26; y < 70; y++) for (int x = 0; x < 800; x++) sandOnly.Set(x, y, 40, 40, 40);
        var so = Hotbar.FirstSlot(sandOnly);
        Check(so == Hotbar.Hand.Unknown, "sand lines with no slots under them: unknown", so.ToString());
        // a strip of the game scene: no hotbar there, so it does not know (and nothing is pressed)
        var none = Hotbar.FirstSlot(Load("hb5"));
        Check(none == Hotbar.Hand.Unknown, "hb5: no hotbar in the picture: unknown", none.ToString());
        // a whole black picture, and one of a single gold line (no slots): unknown
        Check(Hotbar.FirstSlot(new PixFrame(800, 70)) == Hotbar.Hand.Unknown, "a black picture: unknown");
        var line = new PixFrame(800, 70);
        for (int x = 100; x < 700; x++) line.Set(x, 30, 171, 147, 92);
        Check(Hotbar.FirstSlot(line) == Hotbar.Hand.Unknown, "one long gold line (no slots): unknown");
    }

    // ------------------------------------------------------------------------------------------------ lava warning
    static void LavaTests()
    {
        Check(LavaBanner.AreaIn(new Size(2560, 1441)) == new Rectangle(960, 80, 640, 160), "warning area in a 2560x1441 window",
            LavaBanner.AreaIn(new Size(2560, 1441)).ToString());
        Check(LavaBanner.AreaIn(new Size(1920, 1080)) == new Rectangle(720, 60, 480, 120), "warning area scales and stays centred",
            LavaBanner.AreaIn(new Size(1920, 1080)).ToString());

        var pg1 = Load("pg1");
        Check(LavaBanner.SeenInWindow(pg1), "pg1: 'The lava burns!' is seen");
        foreach (string pic in new[] { "pg2", "pg3", "pg4", "pg5", "pg6", "s4", "s6" })
            Check(!LavaBanner.SeenInWindow(Load(pic)), $"{pic}: no lava warning (pg6 has the Cerberus warning)");

        // The same box with other words under the title is some other warning, not lava.
        for (int y = 163; y <= 179; y++)
            for (int x = 1065; x <= 1495; x++) pg1.Set(x, y, 0x95, 0x28, 0x34);
        Check(!LavaBanner.SeenInWindow(pg1), "the same warning box with other words is not taken for lava");
    }

    // ------------------------------------------------------------------------------------------------ mobs
    static void MobTests()
    {
        var s4 = MobFinder.Find(Load("s4"));
        Check(s4.Count == 4, "s4: finds the 4 mob health bars", "found " + s4.Count + ": " + string.Join(" ", s4.Select(b => $"({b.CenterX:0},{b.TopY:0})")));
        var want = new[] { (806.5f, 473f), (1342.5f, 550f), (1915.5f, 600f), (1366.5f, 635f) };
        foreach (var (x, y) in want)
            Check(s4.Any(b => Math.Abs(b.CenterX - x) <= 6 && Math.Abs(b.TopY - y) <= 2), $"s4: bar at ({x},{y}) found");
        Check(s4.All(b => b.Hp >= 0.9f), "s4: all bars are full HP", string.Join(",", s4.Select(b => b.Hp.ToString("0.00"))));

        var s6 = MobFinder.Find(Load("s6"));
        Check(s6.Count == 1 && Math.Abs(s6[0].CenterX - 1209) <= 40 && Math.Abs(s6[0].TopY - 1188) <= 3, "s6: finds the one bar below the player", string.Join(" ", s6.Select(b => $"({b.CenterX:0},{b.TopY:0})")));

        Check(MobFinder.Find(new PixFrame(2560, 1440)).Count == 0, "blank picture has no bars");

        // A window a pixel or two off 2560x1440 is not resized: resizing by such a tiny factor smears the bars' 1-px lines.
        var tall = new PixFrame(2560, 1161);
        for (int x = 100; x < 230; x++) tall.Set(x, 600, 97, 25, 0);
        var refBand = MobFinder.BandToRef(tall);
        refBand.Get(150, 600, out int lr, out int lg, out int lb);
        Check(refBand.W == 2560 && refBand.H == MobFinder.BandHeight && lr == 97 && lg == 25 && lb == 0,
            "a band from a 2560x1441 window keeps its 1-px lines", $"{refBand.W}x{refBand.H} rgb {lr},{lg},{lb}");

        // Purgatory in the red event light (F9 snapshots from the game, window 2560x1441, with the fishing search boxes
        // drawn on). The bars are darker and redder here, or bright orange next to a burning tree. Every bar a person can
        // see must be found, and nothing else (lava, fire trees, the player's own title).
        var purgatory = new (string pic, (float x, float y)[] bars)[] {
            ("pg1", Array.Empty<(float, float)>()),                                                // standing in lava, no monster
            ("pg2", new[] { (1216.5f, 512f) }),                                                     // a Demon Brute straight ahead
            ("pg3", Array.Empty<(float, float)>()),                                                // no monster
            ("pg4", new[] { (1407.5f, 596f), (1600f, 625f), (1724.5f, 545f), (1278f, 740f) }),     // 2 Imps, a Brute, a Hellhound
            ("pg5", new[] { (482f, 513f), (540f, 579f), (1598.5f, 639f), (1986.5f, 621f) }),       // Brute by a fire, Knight, 2 Imps
            ("pg6", new[] { (289.5f, 566f) }),                                                      // a Brute far left
        };
        foreach (var (pic, want2) in purgatory)
        {
            var found = MobFinder.FindInWindow(Load(pic));
            string got = string.Join(" ", found.Select(b => $"({b.CenterX:0},{b.TopY:0})"));
            foreach (var (x, y) in want2)
                Check(found.Any(b => Math.Abs(b.CenterX - x) <= 10 && Math.Abs(b.TopY - y) <= 3), $"{pic}: bar at ({x},{y}) found", got);
            Check(found.Count == want2.Length, $"{pic}: {want2.Length} bar(s) and nothing else", got);
        }

        // The end-game areas (F9 snapshots, 2.12): the bars have a gold frame with the HP numbers inside, and the light
        // changes them again: orange-gold over the bright sand of The Burning Sands, pale gold in the dark Blue City.
        // 'maybe' bars are ones a person sees only in part (cut off by the window edge, covered by another bar, or behind a
        // wall): finding them or not is both fine. Anything else found is wrong.
        var endGame = new (string pic, (float x, float y, float hp)[] bars, (float x, float y)[] maybe)[] {
            ("bs1", new[] { (1028f, 502f, 1f), (1938f, 594f, 1f) }, new[] { (2493f, 631f) }),        // Mummies; one at the right edge
            ("bs2", new[] { (634f, 505f, 1f), (1679.5f, 593f, 1f) }, new[] { (602f, 487f) }),        // one bar half covered by another
            ("bc1", new[] { (1346.5f, 271f, 1f) }, Array.Empty<(float, float)>()),                  // Bluebound Guardian, not hit yet
            ("bc2", new[] { (1240f, 378f, 0.48f) }, new[] { (1637f, 321f) }),                        // hit (480750 / 1000000); one behind a wall
            ("bc3", new[] { (1243.5f, 351f, 0.675f) }, Array.Empty<(float, float)>()),               // hit (675469 / 1000000), boss bar above
        };
        foreach (var (pic, want3, maybe) in endGame)
        {
            var found = MobFinder.FindInWindow(Load(pic));
            string got = string.Join(" ", found.Select(b => $"({b.CenterX:0},{b.TopY:0} hp {b.Hp:0.00} name {b.LabelWidth})"));
            foreach (var (x, y, hp) in want3)
            {
                var bar = found.FirstOrDefault(b => Math.Abs(b.CenterX - x) <= 10 && Math.Abs(b.TopY - y) <= 3);
                Check(bar.Hp > 0 && Math.Abs(bar.Hp - hp) <= 0.07f, $"{pic}: bar at ({x},{y}) found, about {hp:P0} health", got);
            }
            int others = found.Count(b => !want3.Any(w => Math.Abs(b.CenterX - w.x) <= 10 && Math.Abs(b.TopY - w.y) <= 3)
                                       && !maybe.Any(m => Math.Abs(b.CenterX - m.x) <= 20 && Math.Abs(b.TopY - m.y) <= 3));
            Check(others == 0, $"{pic}: nothing else is taken for a bar", got);
        }

        // ...and they read the same as in daylight: health left, and the name's width and colour (for smart hunting)
        var pg4 = MobFinder.FindInWindow(Load("pg4"));
        MobFinder.Bar At(List<MobFinder.Bar> l, float x, float y) => l.FirstOrDefault(b => Math.Abs(b.CenterX - x) <= 10 && Math.Abs(b.TopY - y) <= 3);
        var brute = At(pg4, 1724.5f, 545f);
        var imp = At(pg4, 1407.5f, 596f);
        Check(Math.Abs(brute.Hp - 0.64f) <= 0.05f, "pg4: the hurt Brute's bar reads about 64% (10288 / 16000)", brute.Hp.ToString("0.00"));
        Check(imp.Hp >= 0.95f, "pg4: the Imp's bar reads full", imp.Hp.ToString("0.00"));
        Check(Math.Abs(imp.LabelWidth - 57) <= 3 && !imp.LabelWarm, "pg4: Imp label about 57 px and cream, as in daylight", $"{imp.LabelWidth} px, warm {imp.LabelWarm}");
        Check(Math.Abs(brute.LabelWidth - 106) <= 3 && brute.LabelWarm, "pg4: Brute label about 106 px and orange, as in daylight", $"{brute.LabelWidth} px, warm {brute.LabelWarm}");

        // The name label above each bar tells monster types apart: its width and its colour.
        foreach (var (x, y, w, warm, name) in new[] { (1342.5f, 550f, 57, false, "Imp"), (1915.5f, 600f, 57, false, "Imp"),
                                                     (1366.5f, 635f, 57, false, "Imp"), (806.5f, 473f, 106, true, "Demon Brute") })
        {
            var bar = s4.FirstOrDefault(b => Math.Abs(b.CenterX - x) <= 6 && Math.Abs(b.TopY - y) <= 2);
            Check(Math.Abs(bar.LabelWidth - w) <= 3 && bar.LabelWarm == warm,
                $"s4: {name} label is about {w} px and {(warm ? "orange" : "cream")}", $"{bar.LabelWidth} px, warm {bar.LabelWarm}");
        }
        Check(s6.Count == 1 && Math.Abs(s6[0].LabelWidth - 58) <= 3 && !s6[0].LabelWarm, "s6: Imp label measured too",
            s6.Count == 1 ? $"{s6[0].LabelWidth} px" : "");

        // Two monsters side by side at the same height: a real bar (with its name) is copied next to itself, a few pixels
        // apart. Both must be found, each with its own health and name, and nothing else may change.
        static bool FrameLike(PixFrame f, int x, int y)
        {
            f.Get(x, y, out int r, out int g, out int b);
            return r >= 70 && b * 8 <= r + 8 && g * 100 >= r * 17 && g * 100 <= r * 78;
        }
        foreach (var (pic, x, y) in new[] { ("s4", 806.5f, 473f), ("s4", 1915.5f, 600f), ("pg4", 1724.5f, 545f), ("pg4", 1278f, 740f) })
        {
            PixFrame clean = Load(pic);
            var alone = MobFinder.FindInWindow(clean);
            var bar = At(alone, x, y);
            // the frame's outer ends (its rounded sides reach a little further out than the top line)
            int top = (int)bar.TopY, fl = int.MaxValue, fr = -1;
            for (int yy = top; yy <= top + 14; yy++)
                for (int xx = (int)x - 80; xx <= (int)x + 80; xx++)
                    if (FrameLike(clean, xx, yy)) { fl = Math.Min(fl, xx); fr = Math.Max(fr, xx); }
            var fails = new List<string>();
            foreach (int gap in new[] { 2, 4, 6, 10, 15 })
            {
                PixFrame two = Load(pic);
                int dx = fr - fl + 1 + gap;
                for (int yy = top - 18; yy <= top + 16; yy++)
                    for (int xx = fl; xx <= fr; xx++)
                    {
                        clean.Get(xx, yy, out int r, out int g, out int b);
                        two.Set(xx + dx, yy, r, g, b);
                    }
                var found = MobFinder.FindInWindow(two);
                var left = At(found, x, y);
                var right = At(found, x + dx, y);
                bool ok = left.Hp > 0 && right.Hp > 0 && found.Count == alone.Count + 1 &&
                          Math.Abs(left.Hp - bar.Hp) <= 0.03f && Math.Abs(right.Hp - bar.Hp) <= 0.03f &&
                          Math.Abs(left.LabelWidth - bar.LabelWidth) <= 3 && Math.Abs(right.LabelWidth - bar.LabelWidth) <= 3;
                if (!ok)
                    fails.Add($"gap {gap}: " + string.Join(" ", found.Select(b => $"({b.CenterX:0},{b.TopY:0} hp {b.Hp:0.00} name {b.LabelWidth})")));
            }
            Check(fails.Count == 0, $"{pic}: the bar at ({x},{y}) and a copy 2 to 15 px to its right are both found, with their own health and name",
                string.Join(" | ", fails));
        }

        // speed (information; the real thing runs on a slower or faster PC)
        var band = Load("s4").Crop(0, 120, 2560, 1160);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < 5; i++) MobFinder.Find(band);
        Console.WriteLine($"  info  finding monster bars in a 2560x1160 picture: {sw.Elapsed.TotalMilliseconds / 5:0} ms each");
        foreach (var pic in new[] { "bs1", "bc1" })
        {
            var b2 = Load(pic).Crop(0, 120, 2560, 1160);
            MobFinder.Find(b2);
            sw.Restart();
            for (int i = 0; i < 5; i++) MobFinder.Find(b2);
            Console.WriteLine($"  info  ... in {pic}: {sw.Elapsed.TotalMilliseconds / 5:0} ms each");
        }
        var mm = Load("s4").Crop(2245, 30, 286, 286);
        sw.Restart();
        for (int i = 0; i < 20; i++) MinimapReader.Read(mm);
        Console.WriteLine($"  info  reading the minimap: {sw.Elapsed.TotalMilliseconds / 20:0.0} ms each");
    }
}
