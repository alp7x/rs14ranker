using System.Security.Cryptography;

namespace RsDiff.Core.Library;

/// <summary>Identifies a chart by what is in it, not by the file or the PersistentID: two arrangements with the same
/// id are note for note the same chart. A CDLC update that changes only the bass gets new PersistentIDs for every
/// path, but its lead and rhythm keep their id, so scores, tags and the player's columns follow them (R45).
/// The id covers the path (a rhythm and a bass can be the same notes), main/alt/bonus, the tuning with capo and the
/// cent offset (an alt. lead can be the lead in another tuning, or the same tuning off A440), and every note: time
/// (from the first note, so moving the whole chart with the audio doesn't matter), string, fret, techniques, slides,
/// bends, sustain and the ignore flag.</summary>
public static class ChartId
{
    public static string Of(Arrangement a)
    {
        if (a.Events.Count == 0) return "";
        using var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            w.Write(a.GamePath);
            w.Write(a.Bonus);
            w.Write(a.Represent);
            w.Write(a.StringCount);
            w.Write(a.Capo);
            foreach (int t in a.Tuning) w.Write(t);
            w.Write((int)Math.Round(a.CentOffset));
            double start = a.Events.Min(e => e.Time);
            foreach (var e in a.Events.OrderBy(e => e.Time))
            {
                w.Write((int)Math.Round((e.Time - start) * 1000));
                w.Write(e.Ignore);
                w.Write((int)e.Tech);
                w.Write(e.Notes.Count);
                foreach (var n in e.Notes.OrderBy(n => n.String).ThenBy(n => n.Fret))
                {
                    w.Write((sbyte)n.String);
                    w.Write((sbyte)n.Fret);
                    w.Write((int)n.Tech);
                    w.Write((sbyte)n.SlideTo);
                    w.Write((sbyte)n.SlideUnpitchTo);
                    w.Write((short)Math.Round(n.Bend * 2));
                    w.Write((int)Math.Round(n.Sustain * 100));
                    w.Write(n.Ignore);
                }
            }
        }
        return Convert.ToHexString(SHA256.HashData(ms.GetBuffer().AsSpan(0, (int)ms.Length)), 0, 8);
    }
}
