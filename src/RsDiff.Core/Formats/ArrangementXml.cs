using System.Globalization;
using System.Xml.Linq;

namespace RsDiff.Core.Formats;

/// <summary>Reader for Rocksmith 2014 arrangement XML files (EOF / DLC Builder / toolkit).</summary>
public static class ArrangementXml
{
    public sealed record SongMeta(string Title, string Artist, string Album, int Year, double Tempo);

    private static readonly (string Attr, Tech Flag)[] BoolTech =
    [
        ("hammerOn", Tech.HammerOn), ("pullOff", Tech.PullOff), ("harmonic", Tech.Harmonic),
        ("harmonicPinch", Tech.PinchHarmonic), ("palmMute", Tech.PalmMute), ("mute", Tech.FretHandMute),
        ("tremolo", Tech.Tremolo), ("accent", Tech.Accent), ("linkNext", Tech.LinkNext),
        ("rightHand", Tech.RightHand), ("fretHandMute", Tech.FretHandMute),
    ];

    private static double F(XElement? el, string name, double def = 0) =>
        el?.Attribute(name)?.Value is { Length: > 0 } v &&
        double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : def;

    private static int I(XElement? el, string name, int def = 0) => (int)F(el, name, def);

    private static string T(XElement root, string tag, string def = "") => root.Element(tag)?.Value.Trim() ?? def;

    private static double TD(XElement root, string tag) =>
        double.TryParse(T(root, tag), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : 0;

    private static Note ReadNote(XElement el, bool ignoreDefault = false)
    {
        var t = Tech.None;
        foreach (var (attr, flag) in BoolTech)
            if (I(el, attr) == 1) t |= flag;
        if (I(el, "tap") > 0) t |= Tech.Tap;
        if (I(el, "slap", -1) != -1) t |= Tech.Slap;
        if (I(el, "pluck", -1) != -1) t |= Tech.Pop;
        if (I(el, "vibrato") > 0) t |= Tech.Vibrato;
        int slideTo = I(el, "slideTo", -1);
        if (slideTo >= 0) t |= Tech.Slide;
        int slideUnp = I(el, "slideUnpitchTo", -1);
        if (slideUnp >= 0) t |= Tech.UnpitchedSlide;
        double bend = F(el, "bend");
        var points = el.Elements("bendValues").Elements("bendValue").Select(bv => (T: F(bv, "time"), Step: F(bv, "step")))
            .OrderBy(b => b.T).ToList();
        foreach (var bv in points) bend = Math.Max(bend, bv.Step);
        if (bend > 0) t |= Tech.Bend;
        double time = F(el, "time");
        return new Note
        {
            PreBend = points.Count > 0 && points[0].Step > 0 && points[0].T - time <= 0.02,
            EndsBent = points.Count > 0 && points[^1].Step > 0,
            Time = F(el, "time"), String = I(el, "string"), Fret = I(el, "fret"), Sustain = F(el, "sustain"),
            Tech = t, SlideTo = slideTo, SlideUnpitchTo = slideUnp, Bend = bend, Finger = I(el, "leftHand", -1),
            Ignore = I(el, "ignore") == 1 || ignoreDefault,
        };
    }

    // A DTD in a song file is ignored: no entity expansion from a file made by anyone (R66).
    private static readonly System.Xml.XmlReaderSettings Safe = new() { DtdProcessing = System.Xml.DtdProcessing.Ignore, XmlResolver = null };

    public static (Arrangement Arrangement, SongMeta Meta) Read(Stream stream)
    {
        using var reader = System.Xml.XmlReader.Create(stream, Safe);
        return Read(XDocument.Load(reader));
    }

    public static (Arrangement Arrangement, SongMeta Meta) Read(string path)
    {
        using var stream = File.OpenRead(path);
        return Read(stream);
    }

    public static (Arrangement Arrangement, SongMeta Meta) Read(XDocument doc)
    {
        var root = doc.Root ?? throw new FormatException("Empty XML.");
        if (root.Name.LocalName != "song") throw new FormatException("Not a Rocksmith arrangement XML (root is not <song>).");
        if (root.Element("levels") is null)
            throw new FormatException("XML has no <levels>; probably vocals or showlights, not an instrument arrangement.");

        var meta = new SongMeta(T(root, "title"), T(root, "artistName"), T(root, "albumName"),
            (int)TD(root, "albumYear"), TD(root, "averageTempo"));

        var props = root.Element("arrangementProperties");
        string path = "";
        bool bonus = false, represent = true;
        if (props != null)
        {
            path = I(props, "pathBass") == 1 ? "Bass" : I(props, "pathRhythm") == 1 ? "Rhythm" : I(props, "pathLead") == 1 ? "Lead" : "";
            bonus = I(props, "bonusArr") == 1;
            represent = I(props, "represent", 1) == 1;
        }
        string name = T(root, "arrangement") is { Length: > 0 } arrTag ? arrTag : path.Length > 0 ? path : "Unknown";
        if (path.Length == 0) path = GuessPath(name);

        var arr = new Arrangement { Name = name, Path = path, Bonus = bonus, Represent = represent, Source = "xml" };
        var tun = root.Element("tuning");
        for (int i = 0; i < 6; i++) arr.Tuning[i] = I(tun, $"string{i}");
        arr.Capo = Math.Max(0, (int)TD(root, "capo"));
        arr.CentOffset = TD(root, "centOffset");
        arr.SongLength = TD(root, "songLength");
        foreach (var b in root.Elements("ebeats").Elements("ebeat"))
            arr.Beats.Add((F(b, "time"), I(b, "measure", -1) >= 0));   // lenient like every other attribute (measure="")

        foreach (var ct in root.Elements("chordTemplates").Elements("chordTemplate"))
        {
            var frets = Enumerable.Range(0, 6).Select(i => I(ct, $"fret{i}", -1)).ToArray();
            var fingers = Enumerable.Range(0, 6).Select(i => I(ct, $"finger{i}", -1)).ToArray();
            string disp = ct.Attribute("displayName")?.Value ?? "";
            arr.Templates.Add(new ChordTemplate(ct.Attribute("chordName")?.Value ?? "", frets, fingers, disp.EndsWith("-arp")));
        }

        var phrases = root.Elements("phrases").Elements("phrase")
            .Select(p => (Name: p.Attribute("name")?.Value ?? "", Max: I(p, "maxDifficulty"))).ToList();
        var pis = root.Elements("phraseIterations").Elements("phraseIteration").ToList();
        for (int i = 0; i < pis.Count; i++)
        {
            double start = F(pis[i], "time");
            double end = i + 1 < pis.Count ? F(pis[i + 1], "time") : Math.Max(arr.SongLength, start);
            int pid = I(pis[i], "phraseId");
            var (pname, md) = pid >= 0 && pid < phrases.Count ? phrases[pid] : ("", 0);
            arr.PhraseIterations.Add(new PhraseIteration(start, end, pid, pname, md));
        }

        var levels = new SortedDictionary<int, XElement>();
        foreach (var lv in root.Elements("levels").Elements("level")) levels.TryAdd(I(lv, "difficulty"), lv);

        if (arr.PhraseIterations.Count == 0 && levels.Count > 0)
            arr.PhraseIterations.Add(new PhraseIteration(0, double.MaxValue, 0, "", levels.Keys.Last()));

        XElement LevelFor(int md)
        {
            var lower = levels.Keys.Where(d => d <= md).ToList();
            return levels[lower.Count > 0 ? lower[^1] : levels.Keys.First()];
        }

        foreach (var pi in arr.PhraseIterations)
        {
            if (levels.Count == 0) break;
            var lv = LevelFor(pi.MaxDifficulty);
            bool Inside(double t) => t >= pi.Time && t < pi.EndTime;

            foreach (var n in lv.Elements("notes").Elements("note"))
            {
                if (!Inside(F(n, "time"))) continue;
                var note = ReadNote(n);
                arr.Events.Add(new Event { Time = note.Time, Notes = [note], Ignore = note.Ignore });
            }

            foreach (var c in lv.Elements("chords").Elements("chord"))
            {
                double t = F(c, "time");
                if (!Inside(t)) continue;
                int cid = I(c, "chordId", -1);
                bool ign = I(c, "ignore") == 1;
                var ctech = Tech.None;
                if (I(c, "palmMute") == 1) ctech |= Tech.PalmMute;
                if (I(c, "fretHandMute") == 1) ctech |= Tech.FretHandMute;
                if (I(c, "accent") == 1) ctech |= Tech.Accent;
                if (I(c, "linkNext") == 1) ctech |= Tech.LinkNext;

                var cnotes = c.Elements("chordNote").Select(cn => ReadNote(cn, ign)).ToList();
                foreach (var cn in cnotes) cn.Tech |= ctech;
                bool validChord = cid >= 0 && cid < arr.Templates.Count;
                if (cnotes.Count == 0 && validChord)
                {
                    var tpl = arr.Templates[cid];
                    for (int s = 0; s < 6; s++)
                        if (tpl.Frets[s] >= 0)
                            cnotes.Add(new Note { Time = t, String = s, Fret = tpl.Frets[s], Tech = ctech, Finger = tpl.Fingers[s], Ignore = ign });
                }
                if (validChord)
                    foreach (var cn in cnotes)
                        if (cn.Finger < 0 && cn.String is >= 0 and < 6) cn.Finger = arr.Templates[cid].Fingers[cn.String];
                arr.Events.Add(new Event { Time = t, Notes = cnotes, ChordId = cid, Tech = ctech, HighDensity = I(c, "highDensity") == 1, Ignore = ign });
            }

            foreach (var a in lv.Elements("anchors").Elements("anchor"))
                if (Inside(F(a, "time")))
                    arr.Anchors.Add(new Anchor { Time = F(a, "time"), Fret = I(a, "fret"), Width = (int)Math.Round(F(a, "width", 4)) });

            foreach (var h in lv.Elements("handShapes").Elements("handShape"))
            {
                double s = F(h, "startTime");
                if (!Inside(s)) continue;
                int cid = I(h, "chordId");
                bool arp = cid >= 0 && cid < arr.Templates.Count && arr.Templates[cid].Arpeggio;
                arr.HandShapes.Add(new HandShape(cid, s, F(h, "endTime"), arp));
            }
        }

        arr.Events = arr.Events.OrderBy(e => e.Time).ToList();
        arr.Anchors = arr.Anchors.OrderBy(a => a.Time).ToList();
        for (int i = 0; i < arr.Anchors.Count; i++)
            arr.Anchors[i].EndTime = i + 1 < arr.Anchors.Count ? arr.Anchors[i + 1].Time : arr.SongLength;
        arr.HandShapes = arr.HandShapes.OrderBy(h => h.Start).ToList();

        var secs = root.Elements("sections").Elements("section").ToList();
        for (int i = 0; i < secs.Count; i++)
        {
            double st = F(secs[i], "startTime");
            double en = i + 1 < secs.Count ? F(secs[i + 1], "startTime") : arr.SongLength;
            arr.Sections.Add(new Section(secs[i].Attribute("name")?.Value ?? "", I(secs[i], "number"), st, en));
        }
        arr.ToneChanges = root.Elements("tones").Elements("tone")
            .Select(t => (F(t, "time"), t.Attribute("name")?.Value ?? "")).ToList();

        int maxString = arr.AllNotes().Select(x => x.String).DefaultIfEmpty(0).Max();
        arr.StringCount = arr.IsBass ? (maxString >= 4 ? 5 : 4) : 6;
        return (arr, meta);
    }

    internal static string GuessPath(string name)
    {
        var low = name.ToLowerInvariant();
        return low.Contains("bass") ? "Bass" : low.Contains("rhythm") ? "Rhythm" : "Lead";
    }
}
