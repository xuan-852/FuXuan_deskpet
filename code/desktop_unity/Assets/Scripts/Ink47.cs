#if UNITY_EDITOR || FX_DAILY
using System;
using System.IO;
using UnityEngine;
using FuXuanPet.Soul;
using static UnityEngine.Mathf;

// A packet contains an unordered set of sites in the same unit ball as R40.
// No image decoder, pose, hand, timing, or interpretation of image text here.
internal sealed partial class R41Bloom
{
    const int Header47 = 8, Stride47 = 11, MaxSites47 = 900;
    internal string StarKey47 { get; } = "lotus";

    [FxExport("ink.stars47")]
    static FxUnit Stars47() => FxUnit.Provide("ink.stars47", FxDomain.Startup, FxRuntime.Ink41,
        _ => GalleryFactory47(() => Packet47("local")));

    static Func<R41Bloom> GalleryFactory47(Func<byte[]> local) => new Gallery47(local).Next;

    // The existing Ink41 port still carries a factory. Other implementations
    // ignore this context, without sharing any static state across residents.
    internal static void Prepare47(Func<R41Bloom> factory, int seed, Activity47Choice grant,
        Activity47State state, float space, string acceptedTheme = null)
    {
        if (factory?.Target is Gallery47 gallery)
            gallery.Prepare(seed, grant, state, space, acceptedTheme);
    }

    internal static void Conclude47(Func<R41Bloom> factory, R41Bloom ink,
        float progress, bool finished, bool failed)
    {
        if (factory?.Target is Gallery47 gallery)
            gallery.Conclude(ink, progress, finished, failed);
    }

    // A bounded record of shape and outcome. Never retain raw points from
    // previous imports to compare motifs, nor hold a disposed render object.
    struct Motif47
    {
        internal int Signature;
        internal bool Imported;
        internal Density47 Density;
        internal float Width, Work, Detail, Result;
        internal bool SameSubject(Motif47 other) => Signature == other.Signature ||
            (Imported || other.Imported) && Density.Near(other.Density);
        internal float Affinity(Motif47 other) => Clamp01(1 - .7f * Abs(Width - other.Width)
            - .7f * Abs(Work - other.Work) - .7f * Abs(Detail - other.Detail));
    }

    // Fixed, signed coordinates, with no recentering, scaling or axis alignment.
    // A trilinear histogram avoids a discontinuity when a site jitters across a
    // cell boundary. Keep bounded aggregate mass only, not a previous packet.
    sealed class Density47
    {
        const int Side = 13, Plane = Side * Side;
        readonly float[] mass = new float[Plane * Side];
        readonly float unit;
        Vector3 low = Vector3.one, high = -Vector3.one;

        internal Density47(int count) => unit = 1f / count;

        internal void Add(Vector3 p)
        {
            low = Vector3.Min(low, p);
            high = Vector3.Max(high, p);
            var u = (p + Vector3.one) * ((Side - 1) * .5f);
            int x = Clamp(FloorToInt(u.x), 0, Side - 2);
            int y = Clamp(FloorToInt(u.y), 0, Side - 2);
            int z = Clamp(FloorToInt(u.z), 0, Side - 2);
            float dx = Clamp01(u.x - x), dy = Clamp01(u.y - y), dz = Clamp01(u.z - z);
            int cell = x + y * Side + z * Plane;
            for (int k = 0; k < 2; ++k)
            for (int j = 0; j < 2; ++j)
            {
                int index = cell + j * Side + k * Plane;
                float w = unit * (k == 0 ? 1 - dz : dz) * (j == 0 ? 1 - dy : dy);
                mass[index] += w * (1 - dx);
                mass[index + 1] += w * dx;
            }
        }

        internal bool Near(Density47 other)
        {
            const float extent = .012f;
            if ((low - other.low).sqrMagnitude > extent * extent ||
                (high - other.high).sqrMagnitude > extent * extent) return false;
            float distance = 0, flipX = 0, flipY = 0, flipZ = 0;
            for (int i = 0; i < mass.Length; ++i)
            {
                float a = mass[i], b = other.mass[i], delta = Abs(a - b);
                distance += delta;
                // At most 2.5% of the mass may move. Check local changes too:
                // a small, distinct detail can otherwise hide in a dense motif.
                if (distance > .05f || delta > .20f * Max(unit, other.unit) + .03f * Max(a, b))
                    return false;
                flipX += Abs(a - other.mass[i + Side - 1 - 2 * (i % Side)]);
                flipY += Abs(a - other.mass[i + Side * (Side - 1 - 2 * (i / Side % Side))]);
                flipZ += Abs(a - other.mass[i + Plane * (Side - 1 - 2 * (i / Plane))]);
            }
            // Even a nearly symmetric subject is distinct if it matches a
            // reflection much better than it matches the previous orientation.
            return Min(flipX, Min(flipY, flipZ)) + .00001f >= .5f * distance;
        }
    }

    sealed class Design47
    {
        internal readonly string Key;
        internal readonly Motif47 Motif;
        readonly Site47[] sites;
        readonly int[] handles;

        internal Design47(string key, Site47[] sites, int[] handles)
        {
            Key = key;
            this.sites = sites;
            this.handles = handles;
            // Measure the same spatial descriptors for the original lotus
            // and every image. Brush occupancy estimates drawing effort.
            using var lotus = sites == null ? new R41Bloom() : null;
            int n = sites?.Length ?? lotus.Points.Length;
            var density = new Density47(n);
            const float scale = R40Orbit.Small / R40Orbit.Influence;
            int stride = FloorToInt(2 * scale) + 1;
            var cells = new bool[stride * stride * stride];
            var fine = new bool[27 * cells.Length];
            int work = 0, detail = 0, signature = n;
            float west = 1, east = -1;
            static int Cell(Vector3 p, int stride) =>
                FloorToInt(p.x) + stride * (FloorToInt(p.y) + stride * FloorToInt(p.z));
            for (int i = 0; i < n; ++i)
            {
                var p = sites == null ? lotus.Points[i] : sites[i].Point;
                density.Add(p);
                var grid = (p + Vector3.one) * scale;
                int a = Cell(grid, stride), b = Cell(grid * 3, 3 * stride);
                if (!cells[a]) { cells[a] = true; ++work; }
                if (!fine[b]) { fine[b] = true; ++detail; }
                west = Min(west, p.x);
                east = Max(east, p.x);
                // Order-independent identity; recolouring the same geometry
                // or importing one of the shipped shapes is not a new subject.
                unchecked
                {
                    int stamp = (RoundToInt(p.x * 16384) * 397 ^ RoundToInt(p.y * 16384)) * 397 ^
                        RoundToInt(p.z * 16384);
                    signature += stamp * (stamp ^ (stamp >> 16));
                }
            }
            Motif = new Motif47
            {
                Signature = signature,
                Imported = key == "local", Density = density,
                Width = InverseLerp(.9f, 1.8f, east - west),
                Work = InverseLerp(8, 30, work),
                Detail = InverseLerp(70, 240, detail)
            };
        }

        internal R41Bloom Make() => sites == null ? DailyFloat46() : new R41Bloom(Key, sites, handles);
    }

    sealed partial class Gallery47
    {
        readonly Func<byte[]> local;
        readonly Func<Design47> newWork;
        Design47 featured;
        readonly Motif47[] recent = new Motif47[5];
        Design47[] catalogue;
        int count, sequence, seed, ticket;
        Motif47? lastImport;
        float energy, interest, room;
        string accepted;
        bool prepared;

        internal Gallery47(Func<byte[]> local, Func<Design47> newWork = null)
        {
            this.local = local;
            this.newWork = newWork;
        }
        static float Unit(float v) => float.IsNaN(v) ? .5f : Clamp01(v);

        internal void Prepare(int source, Activity47Choice grant, Activity47State state,
            float space, string acceptedTheme)
        {
            // Store one grant only. No I/O and no choice until an actual work begins.
            prepared = grant.Active && grant.Ticket > 0;
            if (!prepared) return;
            seed = source;
            ticket = unchecked((int)(grant.Ticket ^ (grant.Ticket >> 32)));
            energy = Unit(state.Energy) * (1 - .35f * Unit(state.Fatigue) - .22f * Unit(state.Sleepiness));
            interest = .80f * Unit(state.Interest) + .20f * Unit(grant.Engagement);
            room = Unit(space);
            accepted = acceptedTheme;
        }

        float Score(Design47 candidate)
        {
            var m = candidate.Motif;
            float score = -.42f * Abs(m.Work - energy) - .28f * Abs(m.Detail - interest)
                - .40f * Max(0, m.Width - room) + .12f * m.Width * room;
            // A stable tie preference varies with the resident and grant only.
            score += .25f * Noise43(seed ^ m.Signature, ticket);
            bool seen = false;
            float weight = 1;
            for (int i = 0; i < count; ++i)
            {
                var prior = recent[i];
                bool same = prior.SameSubject(m);
                seen |= same;
                float affinity = m.Affinity(prior);
                // A successful theme lends related shapes appeal. An unproductive
                // attempt discourages similar effort; a pause is not a failure.
                score += weight * (.23f * prior.Result * affinity -
                    (same ? .95f : .10f * interest * affinity));
                weight *= .43f;
            }
            if (m.Imported && !seen && (!lastImport.HasValue || !lastImport.Value.SameSubject(m))) score += 1.35f;
            if (string.Equals(candidate.Key, accepted, StringComparison.Ordinal)) score += 2.5f;
            return score;
        }

        internal R41Bloom Next()
        {
            ++sequence;
            if (!prepared)
            {
                seed = 0;
                ticket = sequence;
                energy = interest = room = .5f;
                accepted = null;
            }
            prepared = false;
            catalogue ??= new[] {
                new Design47("lotus", null, null),
                Parse47("butterfly", Packet47("butterfly")),
                Parse47("koi", Packet47("koi")),
                Parse47("feather", Packet47("feather"))
            };
            var winner = catalogue[0];
            float highest = Score(winner);
            void Consider(Design47 design)
            {
                if (design == null) return;
                float score = Score(design);
                if (score > highest) { highest = score; winner = design; }
            }
            for (int i = 1; i < catalogue.Length; ++i) Consider(catalogue[i]);
            var imported = Parse47("local", local());
            Consider(imported);
            if (newWork != null)
            {
                // Debut once per gallery. An accepted subject takes precedence.
                // Later grants use the same effort, room and recency scores.
                featured ??= newWork();
                if (sequence == 1 && string.IsNullOrEmpty(accepted)) winner = featured;
                else Consider(featured);
            }
            if (imported == null || winner == imported) lastImport = imported?.Motif;
            accepted = null;
            var ink = winner.Make();
            ink.gallery47 = this;
            ink.work47 = sequence;
            count = Min(count + 1, recent.Length);
            Array.Copy(recent, 0, recent, 1, count - 1);
            recent[0] = winner.Motif;
            return ink;
        }

        internal void Conclude(R41Bloom ink, float progress, bool finished, bool failed)
        {
            if (ink == null || ink.gallery47 != this || ink.work47 != sequence) return;
            ink.gallery47 = null;
            float attained = float.IsNaN(progress) ? 0 : Clamp01(progress);
            recent[0].Result = failed ? -1 + .35f * attained : finished ? 1 : .20f * attained;
        }
    }

    Gallery47 gallery47;
    int work47;

    // Allow only the three bundled resources and a single explicitly compiled
    // local asset. A spelling error must not silently substitute another target.
    internal static R41Bloom Star47(string key)
        => key == "lotus" ? DailyFloat46() : Decode47(key, Packet47(key));

    static byte[] Packet47(string key)
    {
        if (key == "local")
        {
            try
            {
                string path = Path.Combine(Application.streamingAssetsPath, "Ink47.bytes");
                if (!File.Exists(path) || (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                    return null;
                using var file = File.OpenRead(path);
                if (file.Length < Header47 || file.Length > Header47 + MaxSites47 * Stride47)
                    return null;
                using var reader = new BinaryReader(file);
                return reader.ReadBytes((int)file.Length);
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }
        string asset = key switch
        {
            "butterfly" => "Ink47Butterfly",
            "koi" => "Ink47Koi",
            "feather" => "Ink47Feather",
            _ => null
        };
        if (asset == null) return null;
        var packet = Resources.Load<TextAsset>(asset);
        return packet ? packet.bytes : null;
    }

    struct Site47
    {
        internal Vector3 Point;
        internal Color32 Hue;
        internal float Power;
        internal float Scale; // Optional procedural accent. Packet sites keep their original size.
        internal bool Edge;
    }

    // FXI47 + version 1 + uint16 count. Each little-endian record contains
    // three signed fixed-point coordinates, RGB, brightness and an edge flag.
    internal static R41Bloom Decode47(string key, byte[] bytes) => Parse47(key, bytes)?.Make();

    static Design47 Parse47(string key, byte[] bytes)
    {
        if (bytes == null || bytes.Length < Header47 ||
            bytes[0] != 'F' || bytes[1] != 'X' || bytes[2] != 'I' ||
            bytes[3] != '4' || bytes[4] != '7' || bytes[5] != 1) return null;
        int n = bytes[6] | bytes[7] << 8;
        if (n < 24 || n > MaxSites47 || bytes.Length != Header47 + n * Stride47) return null;
        var sites = new Site47[n];
        using var reader = new BinaryReader(new MemoryStream(bytes, Header47, n * Stride47, false));
        for (int i = 0; i < n; ++i)
        {
            var p = new Vector3(reader.ReadInt16(), reader.ReadInt16(), reader.ReadInt16()) / 32767f;
            var colour = new Color32(reader.ReadByte(), reader.ReadByte(), reader.ReadByte(), 255);
            byte power47 = reader.ReadByte(), edge = reader.ReadByte();
            if (p.sqrMagnitude > .96f * .96f || power47 == 0 || edge > 1) return null;
            sites[i] = new Site47 { Point = p, Hue = colour, Power = power47 / 255f, Edge = edge == 1 };
        }
        int[] salient = Features47(sites);
        return salient == null ? null : new Design47(key, sites, salient);
    }

    // Use distinctive, well-separated real sites. This is a set of stable
    // addresses, not an ordered stroke. R39Canvas chooses the next target.
    static int[] Features47(Site47[] sites)
    {
        var nearest = new float[sites.Length];
        var selected = new int[10];
        for (int k = 0; k < selected.Length; ++k)
        {
            int best = -1;
            float score = 0;
            for (int i = 0; i < sites.Length; ++i)
            {
                var s = sites[i];
                nearest[i] = k == 0 ? s.Point.sqrMagnitude :
                    Min(nearest[i], (s.Point - sites[selected[k - 1]].Point).sqrMagnitude);
                float value = nearest[i] * (.6f + .4f * s.Power) * (s.Edge ? 1.35f : 1f);
                if (value > score) { score = value; best = i; }
            }
            if (best < 0 || score < .0001f) return null;
            selected[k] = best;
        }
        return selected;
    }

    R41Bloom(string key, Site47[] sites, int[] salient)
    {
        StarKey47 = key;
        Points = new Vector3[sites.Length];
        view = new Vector3[sites.Length];
        Details = new Vector3[salient.Length];
        for (int i = 0; i < salient.Length; ++i) Details[i] = sites[salient[i]].Point;
        // R43 uses the first range for rim lighting and one site for a flare.
        stamens = sites.Length;
        companions = salient[0] + 1;
        var seeds = new Spark[2 * sites.Length];
        for (int i = 0; i < sites.Length; ++i)
        {
            var site = sites[i];
            Points[i] = site.Point;
            bool feature = Array.IndexOf(salient, i) >= 0;
            // A companion mote inherits its site's receipt. Only the actual
            // feature is pinned. Neighbours remain free to leave on contact.
            for (int j = 0; j < 2; ++j)
            {
                int id = i * 2 + j;
                bool pin = feature && j == 0;
                float phase = Noise43(id, 1) * Tau;
                var offset = j == 0 ? Vector3.zero :
                    new Vector3(.017f * Cos(phase), .017f * Sin(phase), .064f * (Noise43(id, 2) - .5f));
                seeds[id] = new Spark
                {
                    Site = i, Rest = site.Point + offset, Fixed = pin,
                    Ink = site.Hue, Core = Color32.Lerp(site.Hue, RGB(0xfff4cf), pin ? .83f : .2f + .25f * Noise43(id, 3)),
                    Size = pin ? 1.84f : (.85f + .46f * Noise43(id, 4)) * (j == 0 ? 1 : .8f),
                    Light = pin ? 1.16f : site.Power * (j == 0 ? 1.12f : .62f),
                    Phase = phase, Pitch = Noise43(id, 6), Rim = site.Edge,
                    Wave = 4 * site.Point.x + 5 * site.Point.y + .31f * phase,
                    Looseness = pin ? 0 : Pow(Noise43(id, 7), 1.45f),
                    Patience = Noise43(id, 8)
                };
                if (site.Scale > 0) seeds[id].Size *= site.Scale;
            }
        }
        // 1,800 motes * 5 quads + the existing bounded wake fit the 12k mesh.
        field = new FireflyField(seeds, dew: true, integrated: true);
        paint = Fireflies;
        WithFloat44();
    }
}
#endif
