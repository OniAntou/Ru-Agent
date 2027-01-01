using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;

namespace RuApp.Controls;

/// <summary>One thing the sprite shader draws; the layout matches its <c>Sprite</c> struct.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct NebulaSprite
{
    public Vector4 Arc;    // centre, radius, start angle
    public Vector4 Shape;  // head and tail distance, width, alpha
    public Vector4 Color;  // rgb, kind

    public const float Streak = 0, Head = 1, Twinkle = 2;
}

/// <summary>
/// The Nebula theme's meteor shower, in chat-area DIPs. Headings follow one dome around a
/// centre below the right edge. Thin meteors fly almost straight; every third bright one
/// bends along the dome. The population is held steady so the sky never empties or floods.
/// </summary>
internal sealed class NebulaMeteors
{
    public const int Capacity = 640;
    public const int FaintCount = 210, BrightCount = 22, TwinkleCount = 16;
    private const float StraightRadius = 6000;

    private static readonly Vector3[] Tints =
    [
        Rgb(255, 170, 90), Rgb(105, 224, 230), Rgb(176, 150, 255), Rgb(140, 190, 255), Rgb(150, 255, 190), Rgb(255, 150, 200), Rgb(225, 236, 255),
    ];
    private static readonly Vector3 Faint = Rgb(190, 214, 255);
    private static readonly Vector3 TwinkleTint = Rgb(180, 205, 255);

    internal sealed class Meteor
    {
        public Vector2 Centre;
        public float Radius, StartAngle, Age, Life, Length, Speed, Width, Alpha;
        public bool Bright, Bends;
        public Vector3 Color;

        public Vector2 PointAt(float distance)
        {
            var angle = StartAngle - distance / Radius;
            return Centre + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * Radius;
        }
    }

    private readonly List<Meteor> _faint = [], _bright = [];
    private readonly (Vector2 At, float Size, float Speed, float Phase)[] _twinkles = new (Vector2, float, float, float)[TwinkleCount];
    private readonly Random _random;
    private Vector2 _origin, _area, _seededArea;
    private float _faintDue, _brightDue, _clock;
    private int _brightSpawned, _faintTarget, _brightTarget;

    public NebulaMeteors(int seed = 11) => _random = new Random(seed);

    internal IReadOnlyList<Meteor> FaintMeteors => _faint;
    internal IReadOnlyList<Meteor> BrightMeteors => _bright;

    /// <summary>
    /// Fits the shower to the window: <paramref name="origin"/> is the chat area's top-left
    /// corner and <paramref name="area"/> its size. The first fit, or a large change of size,
    /// starts a sky already in flight; a small one keeps the meteors that are flying.
    /// </summary>
    public void Fit(Vector2 origin, Vector2 area)
    {
        if (Vector2.Distance(origin, _origin) < 1 && Vector2.Distance(area, _area) < 1) return;
        _origin = origin;
        _area = area;

        var scale = Math.Clamp((origin.X + area.X) * (origin.Y + area.Y) / (1440f * 789f), 0.6f, 1.8f);
        _faintTarget = (int)(FaintCount * scale);
        _brightTarget = (int)(BrightCount * scale);

        // Dragging a window edge or the sidebar splitter must not respawn the sky every frame.
        if (Vector2.Distance(area, _seededArea) < 0.25f * _seededArea.Length()) return;
        _seededArea = area;

        _faint.Clear();
        _bright.Clear();
        _faintDue = _brightDue = 0;
        _brightSpawned = 0;
        for (var i = 0; i < _faintTarget; i++) _faint.Add(Spawn(false, (i + Next()) / _faintTarget));
        for (var i = 0; i < _brightTarget; i++) _bright.Add(Spawn(true, (i + Next()) / _brightTarget));
        for (var i = 0; i < _twinkles.Length; i++)
        {
            _twinkles[i] = (new Vector2(Pick(30 - origin.X, area.X - 20), Pick(20, area.Y * 0.7f)),
                Pick(3, 7), Pick(0.6f, 1.8f), Pick(0, 7));
        }
    }

    public void Step(float seconds)
    {
        _clock += seconds;
        Advance(_faint, ref _faintDue, _faintTarget, bright: false, seconds);
        Advance(_bright, ref _brightDue, _brightTarget, bright: true, seconds);
    }

    private void Advance(List<Meteor> list, ref float due, int target, bool bright, float seconds)
    {
        due += seconds * target / (bright ? 2.7f : 2.1f);
        while (due >= 1)
        {
            due--;
            list.Add(Spawn(bright, 0));
        }

        for (var i = list.Count - 1; i >= 0; i--)
        {
            list[i].Age += seconds;
            if (list[i].Age >= list[i].Life) list.RemoveAt(i);
        }
    }

    private Meteor Spawn(bool bright, float aged)
    {
        var bends = bright && _brightSpawned % 3 == 0;
        var left = -_origin.X;
        var start = new Vector2(
            bends ? Pick(_area.X * 0.17f, _area.X * 0.94f) : Pick(left, _area.X * 1.36f),
            Pick(-_origin.Y - 140, _area.Y * (bright ? 0.54f : 0.73f)));
        var centre = new Vector2(_area.X * 1.405f, _area.Y * 1.297f);
        var from = start - centre;
        var angle = MathF.Atan2(from.Y, from.X);
        var radius = bends ? MathF.Max(420, from.Length()) : StraightRadius;
        var life = bright ? Pick(2.0f, 3.4f) : Pick(1.4f, 2.8f);
        return new Meteor
        {
            Centre = start - new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * radius,
            Radius = radius,
            StartAngle = angle,
            Bright = bright,
            Bends = bends,
            Life = life,
            Age = aged * life,
            Length = bright ? Pick(300, 520) : Pick(90, 320),
            Speed = bright ? Pick(130, 220) : Pick(110, 210),
            Width = bright ? Pick(1.8f, 2.8f) : Pick(0.7f, 1.4f),
            Alpha = bright ? Pick(0.85f, 1) : Pick(0.34f, 0.88f),
            Color = bright ? Tints[_brightSpawned++ % Tints.Length] : FaintColor(),
        };
    }

    /// <summary>Most thin meteors are pale blue; about one in four carries a softened tint.</summary>
    private Vector3 FaintColor() =>
        Next() < 0.25f ? Vector3.Lerp(Faint, Tints[_random.Next(Tints.Length)], 0.6f) : Faint;

    /// <summary>How visible a meteor is right now: it fades in, fades out and dims behind the greeting.</summary>
    internal static float AlphaOf(Meteor meteor, Vector2 head, Vector2 calm)
    {
        var k = meteor.Age / meteor.Life;
        if (k >= 1) return 0;
        var envelope = MathF.Min(1, k / 0.14f) * (k > 0.66f ? (1 - k) / 0.34f : 1);
        var x = (head.X - calm.X) / 380;
        var y = (head.Y - calm.Y) / 80;
        var quiet = MathF.Exp(-(x * x * x * x + y * y * y * y));
        return meteor.Alpha * envelope * (1 - 0.75f * quiet);
    }

    /// <summary>
    /// Writes the streaks first, then the heads and twinkles, and returns both counts.
    /// </summary>
    public (int Streaks, int Glows) Write(Span<NebulaSprite> sprites, Vector2 calm)
    {
        var count = 0;
        WriteStreaks(_faint, sprites, calm, ref count);
        WriteStreaks(_bright, sprites, calm, ref count);

        void WriteStreaks(List<Meteor> list, Span<NebulaSprite> target, Vector2 calmPoint, ref int index)
        {
            foreach (var meteor in list)
            {
                if (index < target.Length && Sprite(meteor, calmPoint, NebulaSprite.Streak) is { } streak) target[index++] = streak;
            }
        }

        var streaks = count;
        foreach (var meteor in _bright)
        {
            if (count < sprites.Length && Sprite(meteor, calm, NebulaSprite.Head) is { } head) sprites[count++] = head;
        }

        foreach (var (at, size, speed, phase) in _twinkles)
        {
            if (count >= sprites.Length) break;
            sprites[count++] = new NebulaSprite
            {
                Arc = new Vector4(at, 1, 0),
                Shape = new Vector4(0, 0, size, 0.12f + 0.6f * (0.5f + 0.5f * MathF.Sin(_clock * speed + phase))),
                Color = new Vector4(TwinkleTint, NebulaSprite.Twinkle),
            };
        }

        return (streaks, count - streaks);
    }

    private static NebulaSprite? Sprite(Meteor meteor, Vector2 calm, float kind)
    {
        var head = meteor.Speed * meteor.Age;
        var tail = MathF.Max(0, head - meteor.Length);
        var alpha = AlphaOf(meteor, meteor.PointAt(head), calm);
        if (alpha < 0.01f || head - tail < 1) return null;
        return new NebulaSprite
        {
            Arc = new Vector4(meteor.Centre, meteor.Radius, meteor.StartAngle),
            Shape = new Vector4(head, tail, meteor.Width, alpha),
            Color = new Vector4(meteor.Color, kind),
        };
    }

    private float Next() => (float)_random.NextDouble();

    private float Pick(float from, float to) => from + Next() * (to - from);

    private static Vector3 Rgb(byte r, byte g, byte b) => new(r / 255f, g / 255f, b / 255f);
}
