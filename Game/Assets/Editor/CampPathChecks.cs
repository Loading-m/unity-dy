#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using Fenghuo.Game.Battle;
using UnityEngine;

// Standalone editor checks. Never enter Play mode or send viewer events.
public static class CampPathChecks
{
    static readonly float[] Padding = { .35f, .56f, .76f };
    static readonly float[] Lanes = { 0f, -15f, 15f };
    static readonly float[] GuardFile = { -4.1f, 4.1f, -7.3f, 7.3f };
    static readonly Vector2[] FreeForAll =
    {
        new Vector2(-6f, 54.6f), new Vector2(25.4f, 35.2f),
        new Vector2(6f, 19.65f), new Vector2(-25.4f, 35.2f)
    };

    [UnityEditor.MenuItem("Fenghuo/验证九帐与援军通道")]
    public static void Verify()
    {
        var layout = CampSite.Layout;
        if (layout.Length != 9 || CampSite.All.Length != 3)
            throw new InvalidOperationException("Expected three objectives and nine physical tents");
        var names = new HashSet<string>(StringComparer.Ordinal);
        var sources = new HashSet<string>(StringComparer.Ordinal);
        foreach (var main in CampSite.All) sources.Add(main.file);
        foreach (var site in layout)
        {
            if (string.IsNullOrEmpty(site.node) || !names.Add(site.node) || !sources.Contains(site.file) ||
                !(site.radius > 0 && site.scale > 0 && site.ceiling > .6f))
                throw new InvalidOperationException("Missing tent, duplicate node or incorrect site specification " + site.node);
        }
        foreach (var main in CampSite.All)
        {
            int found = 0;
            foreach (var site in layout)
                if (site.file == main.file && (site.center - main.center).sqrMagnitude < 1e-6f &&
                    Mathf.Abs(main.radius - site.radius) < .0001f) found++;
            if (found != 1) throw new InvalidOperationException("Main tent moved or duplicated " + main.file);
        }
        var check = new Routes();
        foreach (float pad in Padding)
        {
            check.StaticMap(false, pad);
            check.StaticMap(true, pad);
            check.Convoy(pad);
            // On the very same instance a convoy -> seal transition must restore all tents.
            check.RestoreThird(pad);
        }
        Debug.Log($"[CampRoutes] PASS 3 objectives, 9 tents, {check.routes} routes, " +
                  $"{check.detours} detours, {check.pairs} two-way tent crossings, " +
                  $"{check.projections} projections, {check.musters} deployment candidates, " +
                  $"max {check.longest} waypoints. Padding 0.35 / 0.56 / 0.76.");
    }

    sealed class Routes
    {
        readonly FieldNavigation nav = new FieldNavigation();
        readonly System.Random rng = new System.Random(0x37C05);
        float pad;
        string area;
        public int routes, detours, pairs, projections, musters, longest;

        void Fail(string reason, Vector2 a, Vector2 b)
        {
            throw new InvalidOperationException($"[CampRoutes] {area} pad={pad:F2} {reason} " +
                                                $"{a.ToString("F4")} -> {b.ToString("F4")}");
        }

        Vector2 Project(Vector2 raw)
        {
            var p = nav.Project(raw);
            if (float.IsNaN(p.x) || float.IsNaN(p.y) || !nav.Walkable(p) ||
                (p - nav.Project(p)).sqrMagnitude > .000004f)
                Fail("unsafe or unstable projection", raw, p);
            projections++;
            return p;
        }

        void Travel(Vector2 a, Vector2 b, bool mustDetour = false)
        {
            if (!nav.Walkable(a) || !nav.Walkable(b)) Fail("unwalkable endpoint", a, b);
            bool clear = nav.Clear(a, b);
            if (mustDetour && clear) Fail("route crossed a solid object", a, b);
            if (!clear) detours++;
            Vector2 at = a;
            int steps = 0;
            while ((at - b).sqrMagnitude > .001f && steps < 32)
            {
                Vector2 next = nav.Next(at, b);
                if (!nav.Walkable(next) || !nav.Clear(at, next) ||
                    (at - next).sqrMagnitude < .000001f)
                    Fail("blocked waypoint " + next.ToString("F4"), at, b);
                at = next;
                steps++;
            }
            if (!((at - b).sqrMagnitude <= .001f)) Fail("route failed to finish", a, b);
            longest = Mathf.Max(longest, steps);
            routes++;
        }

        void Crossing(CampSite site, bool royal)
        {
            Vector2 c = site.center;
            if (nav.Walkable(c)) Fail("walkable tent " + site.node, c, c);
            Project(c);
            // Both northern tents sit beyond the third-field limit. They must
            // become actual navigation obstacles as soon as the march starts.
            if (!royal && c.y - site.radius - pad > 55.3f) return;
            float reach = site.radius + pad + .4f;
            for (int i = 0; i < 32; ++i)
            {
                float phase = i * Mathf.PI / 32;
                Vector2 axis = new Vector2(Mathf.Cos(phase), Mathf.Sin(phase)) * reach;
                if (!nav.Walkable(c - axis) || !nav.Walkable(c + axis)) continue;
                var from = Project(c - axis);
                var to = Project(c + axis);
                Travel(from, to, true);
                Travel(to, from, true);
                pairs++;
                return;
            }
            Fail("no opposite approaches to " + site.node, c, c);
        }

        public void StaticMap(bool royal, float padding)
        {
            pad = padding;
            area = royal ? "royal" : "seals";
            nav.Configure(royal, null, pad);
            foreach (var site in CampSite.Layout)
            {
                Crossing(site, royal);
                for (int i = 0; i < 16; i++)
                {
                    float a = Mathf.PI * i / 8;
                    Vector2 axis = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
                    Project(site.center + axis * (site.radius + pad - .001f));
                }
            }
            // Deliberately sample even outside the legal rectangle and inside
            // obstacles. Use a private random stream, independent of play state.
            for (int i = 0; i < 160; ++i)
            {
                Vector2 Trial() => new Vector2((float)(rng.NextDouble() * 58 - 29),
                    (float)(rng.NextDouble() * (royal ? 82 : 43) + 17));
                Travel(Project(Trial()), Project(Trial()));
            }
            if (royal) FourthField();
            else ThirdField();
        }

        void Entrant(Vector2 p, float allowed = .002f)
        {
            Vector2 q = Project(p);
            if ((q - p).sqrMagnitude > allowed * allowed)
                Fail("entry pushed out of gate", p, q);
            musters++;
        }

        void ThirdField()
        {
            foreach (float x in GuardFile)
            for (int col = -1; col <= 1; col++)
            for (int row = 0; row <= 2; row++)
            {
                Vector2 from = new Vector2(x + col * 1.1f, 54.75f - row * .52f);
                Entrant(from);
                foreach (var lane in Lanes) Travel(from, new Vector2(lane, 34));
            }
            foreach (var gate in FreeForAll)
            {
                Entrant(gate);
                foreach (var lane in Lanes) Travel(gate, new Vector2(lane, 34));
            }
            foreach (float x in Lanes)
            {
                // Include the two outside corners of the defensive bow line.
                for (int i = 0; i <= 10; i++)
                for (int j = 0; j <= 10; j++)
                    Entrant(new Vector2(x + (i * .2f - 1f) * 4.05f, 39.3f + .08f * j));
            }
        }

        void FourthField()
        {
            Travel(new Vector2(0, 38), new Vector2(0, 88), true);
            foreach (int sign in new[] { -1, 1 })
            {
                var a = new Vector2(sign * 8, 38);
                var b = new Vector2(sign * 8, 88);
                if (!nav.Clear(a, b) || !nav.Clear(b, a)) Fail("lost cavalry avenue", a, b);
                Travel(a, b);
                Travel(b, a);
            }
            foreach (float x in Lanes)
            foreach (float offset in new[] { -3.7f, 0, 3.7f })
            foreach (float across in new[] { -13.6f, -8, -4, 0, 4, 8, 13.6f })
                Travel(new Vector2(x + offset, 34), new Vector2(across, 85));
            for (int n = 0; n < 4; ++n)
            {
                const float transition = LegionFormationSystem.RoyalAvenue;
                float side = (n & 1) == 0 ? -1f : 1f;
                float guardOrigin = side * (n < 2 ? 4.1f : 8.35f) * 1.48f;
                for (int col = -1; col <= 1; col++)
                for (int row = 0; row <= 2; row++)
                {
                    var rear = new Vector2(guardOrigin + col * 1.1f, 94.15f - row * .52f);
                    Entrant(rear);
                    Travel(rear, new Vector2(side * 10, 88));
                }
                void CheckMuster(float depth)
                {
                    Vector2 gate = LegionFormationSystem.RoyalMusterPoint(n, depth);
                    bool avenue = depth >= transition;
                    if (Mathf.Abs(gate.y - depth) > .001f || gate.x * side <= 0 ||
                        avenue && Mathf.Abs(gate.x - side * 8f) > .001f)
                        Fail("wrong royal reinforcement corridor", gate, new Vector2(side * 8, depth));
                    for (int col = -1; col <= 1; col++)
                    for (int row = 0; row <= 2; row++)
                    {
                        Vector2 p = gate + new Vector2(col * (avenue ? .50f : 1.1f), row * .52f);
                        Entrant(p);
                    }
                    Travel(Project(gate), new Vector2(Mathf.Sign(gate.x) * 8, 85));
                }
                CheckMuster(21.45f);
                for (int i = 215; i <= 584; ++i) CheckMuster(i / 10f);
                CheckMuster(transition - .0001f);
                CheckMuster(transition);
                CheckMuster(transition + .0001f);
            }
        }

        public void Convoy(float padding)
        {
            area = "convoy";
            pad = padding;
            nav.Configure(false, Array.Empty<Vector2>(), pad);
            foreach (var site in CampSite.Layout)
                if (site.center.y <= 55.3f && !nav.Walkable(site.center))
                    Fail("invisible tent remained on cart lane", site.center, site.center);
            if (!nav.Clear(new Vector2(0, 38), new Vector2(0, 55)))
                Fail("convoy centre blocked", new Vector2(0, 38), new Vector2(0, 55));
            var carts = new Vector2[4];
            foreach (float z in new[] { 22f, 30f, 37.7f })
            foreach (int mask in new[] { 1, 6, 15, 0 })
            {
                for (int i = 0; i < 4; i++) carts[i] = new Vector2((i - 1.5f) * 4.8f, z);
                nav.Configure(false, carts, pad, mask);
                for (int i = 0; i < 4; i++)
                {
                    bool present = (mask & (1 << i)) != 0;
                    Vector2 a = carts[i] - Vector2.up * 2.8f;
                    Vector2 b = carts[i] + Vector2.up * 2.8f;
                    if (nav.Walkable(carts[i]) == present || nav.Clear(a, b) == present)
                        Fail("cart mask and obstacle disagree", a, b);
                    Travel(a, b, present);
                }
            }
        }

        public void RestoreThird(float padding)
        {
            area = "seals-after-convoy";
            nav.Configure(false, null, padding);
            foreach (var site in CampSite.Layout)
                if (site.center.y <= 55.3f && nav.Walkable(site.center))
                    Fail("static tent not restored", site.center, site.center);
            Travel(new Vector2(0, 38), new Vector2(0, 53), true);
        }
    }
}
#endif
