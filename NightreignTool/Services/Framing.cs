using System;
using NightreignTool.GameData;

namespace NightreignTool.Services;

/// <summary>Where the camera has to be for a creature.</summary>
/// <param name="Distance">Metres from the point it looks at.</param>
/// <param name="Height">Metres from the ground to that point.</param>
/// <param name="Angle">Degrees from the lower to the upper edge of the picture.</param>
/// <param name="Chase">The share of the way that it goes after the creature in each frame; -1: the game's own, 0.15.</param>
/// <param name="Head">Metres from the ground to the creature's head, for a view out of its eyes.</param>
public readonly record struct CameraView(double Distance, double Height, double Angle, double Chase = -1, double Head = 0);

/// <summary>
/// The camera of one creature that the player is: a picture at rest that fits what one sees of it, and in a move it goes back and up only as far as the body needs it, before the body gets there;
/// then slowly home again. The game itself goes on from one wanted place to the next, 5 % of the way in each frame, so it is a third of a second late: the look ahead makes up for that.
/// </summary>
/// <param name="body">Its pictures; null: nobody has measured it, and its size has to do.</param>
/// <param name="size">How many times its normal size.</param>
/// <param name="capsule">Height and half the width that the game's physics give it.</param>
public sealed class Framing(BodyFrames.Body? body, float size, (float Height, float Radius) capsule)
{
    private const double Aspect = 16 / 9.0, Near = 0.6, Margin = 0.92, LongestLook = 0.25, FramesEachSecond = 60;

    /// <summary>In seconds: how far ahead the body has to stay in the picture, and how late the game's camera is.</summary>
    private const double LookAhead = 0.4, Late = 0.35;

    /// <summary>How fast the camera comes home: metres a second, for a giant that is seen from afar so many times faster; and never less than this share of the way in a second.</summary>
    private const double Back = 2, BackAt = 5, BackShare = 0.9;

    /// <summary>How fast it goes away, in metres a second, or so many times its distance at rest: a leap needs less, and for a flight nobody wants to be torn away.</summary>
    private const double Away = 18, AwayShare = 3;

    /// <summary>The game takes no point higher than 10 m over the ground and no distance over 100 m.</summary>
    public const double Highest = 10, Lowest = 0.4, Farthest = 60, FarthestInMove = 90;

    /// <summary>Never nearer and never narrower than the game shows the hero, however small somebody is.</summary>
    public const double Nearest = CameraService.NormalDistance, Narrowest = CameraService.NormalAngle;

    /// <summary>What the game does by itself, and the most that is asked of it: beyond that the picture shakes with every step.</summary>
    private const double OwnChase = 0.15, FastestChase = 0.6, MayLag = 0.3;

    private const double LeastSeen = 0.25, LikeTall = 0.9;

    private int _set = -1;
    private Extent _rest;
    private CameraView _home, _now;

    /// <summary>The picture while it stands and walks.</summary>
    public CameraView Home(int set)
    {
        if (set == _set) return _home;
        _rest = (body?.HomeOf(set) ?? new Extent(capsule.Height, 0, capsule.Radius)) * size;
        _home = At(_rest);
        if (_set < 0) _now = _home;
        _set = set;
        return _home;
    }

    /// <summary>Where the camera has to be now.</summary>
    /// <param name="set">Which of its sets of moves it uses.</param>
    /// <param name="animation">What its body does, with the number of the set.</param>
    /// <param name="time">For how many seconds already.</param>
    /// <param name="seconds">Since the last look.</param>
    public CameraView Look(int set, int animation, float time, double seconds)
    {
        var home = Home(set);
        var (wanted, may, speed) = (home, (Low: double.MinValue, High: double.MaxValue), 0f);
        if (body?.Move(animation) is { Length: > 0 } pictures)
        {
            var need = Within(pictures, time, LookAhead) * size;
            var peak = 0f;
            foreach (var p in pictures) peak = MathF.Max(peak, p.Top * size);
            (wanted, may) = For(home, need, Within(pictures, time + (float)Late, 0) * size, _rest.Reach, peak);
            speed = need.Speed;
        }

        double passed = Math.Clamp(seconds, 0, LongestLook), least = Back * Math.Max(1, home.Distance / BackAt);
        double Slowly(double from, double to) => from + Math.Clamp(to - from, -Math.Max(least, BackShare * Math.Abs(to - from)) * passed, Math.Max(least, BackShare * Math.Abs(to - from)) * passed);
        var away = _now.Distance + Math.Max(Away, AwayShare * home.Distance) * passed;
        var distance = wanted.Distance > _now.Distance ? Math.Min(wanted.Distance, away) : Slowly(_now.Distance, wanted.Distance);
        var height = Math.Abs(wanted.Height - home.Height) > Math.Abs(_now.Height - home.Height) ? wanted.Height : Math.Clamp(Slowly(_now.Height, wanted.Height), may.Low, may.High);
        return _now = home with { Distance = distance, Height = height, Chase = ChaseFor(speed, distance, home.Angle) };
    }

    /// <summary>Everything the body takes up from this second on, for so long.</summary>
    public static Extent Within(ReadOnlySpan<Extent> pictures, float time, double seconds)
    {
        var first = Math.Clamp((int)(time / BodyFrames.Step), 0, pictures.Length - 1);
        var end = Math.Min(pictures.Length, first + 2 + (int)Math.Round(seconds / BodyFrames.Step));
        var all = pictures[first];
        foreach (var p in pictures[(first + 1)..end]) all = new Extent(MathF.Max(all.Top, p.Top), MathF.Min(all.Low, p.Low), MathF.Max(all.Reach, p.Reach), MathF.Max(all.Speed, p.Speed));
        return all;
    }

    /// <summary>The picture at rest: a man fills half of it, as the game has it for the heroes; the bigger somebody is the more of it he fills, and the wider the camera sees. Who is long and low, on four legs, counts as
    /// tall as he would have to be to fill as much of the picture's height as he fills of its width.</summary>
    public static CameraView At(Extent rest)
    {
        double low = rest.Top > 0.3f ? Math.Max(rest.Low, 0) : rest.Low, tall = Math.Max(rest.Top - low, 0.4);
        var big = Math.Max(tall, LikeTall * rest.Reach);
        var angle = Between(big, 2.5, 10, Narrowest, 62);
        var half = Half(angle);
        var room = big <= 4 ? Between(big, 1.8, 4, 1.88, 1.6) : Between(big, 4, 14, 1.6, 1.3);
        var distance = Math.Max(room * big / (2 * half), rest.Reach / (Aspect * half)) + Near * rest.Reach;
        var height = Math.Clamp(low + Between(tall, 1.8, 8, 0.8, 0.55) * tall, 0.55, Highest);
        distance = Math.Max(distance, (rest.Top - height) / (Margin * half) + Near * rest.Reach); // the point may not go as high as a giant would need it
        return new CameraView(Math.Clamp(distance, Nearest, Farthest), height, angle, -1, low + 0.92 * tall);
    }

    /// <summary>
    /// The picture in a move: no nearer than at rest, and its point as near to the one at rest as the body allows it. The ground under a leap belongs in the picture too, as long as that takes the camera no farther than
    /// twice as far away: so the creature jumps in the picture, and not the picture with it. For one that flies high the camera goes much farther back, unless even that would not do for the whole flight.
    /// </summary>
    /// <param name="need">What the body takes up in the time that counts.</param>
    /// <param name="later">What it takes up when the camera gets there: when it falls from high up, one picture cannot hold where it is and where it will be.</param>
    /// <param name="reach">How far to the side it goes at rest.</param>
    /// <param name="peak">The highest it gets in the whole move.</param>
    /// <returns>And how low and how high the point may be with the body still in the picture.</returns>
    public static (CameraView View, (double Low, double High) May) For(CameraView home, Extent need, Extent later, float reach, float peak)
    {
        var free = (double.MinValue, double.MaxValue);
        double half = Half(home.Angle), side = Math.Min(Math.Max(need.Reach, reach), 2.5 * reach + 3), low = Math.Max(need.Low, -0.3), top = need.Top;
        if (top - low < 0.2) return (home, free); // under the ground
        var usual = Math.Max(1.9 * home.Distance, home.Distance + 6);
        var distance = Math.Clamp(Math.Max((top - Math.Min(low, 0)) / (2 * Margin * half), side / (Aspect * half) * 0.85) + Near * side, home.Distance, usual);
        double FarFor(double height) => (height - Highest) / (Margin * half) + Near * side; // the point goes no higher
        if (FarFor(peak) <= Math.Min(FarthestInMove, Math.Max(5 * home.Distance, home.Distance + 30))) distance = Math.Max(distance, FarFor(top));
        var up = half * (distance - Near * side) * Margin;
        if (top - low > 2 * up) (low, top) = (Math.Max(later.Low, -0.3), later.Top);
        double lowest = Math.Clamp(top - up, Lowest, Highest), highest = Math.Clamp(low + up, Lowest, Highest); // so high that its top is in the picture, no higher than that its feet are
        if (lowest > highest) lowest = highest = Math.Clamp((lowest + highest) / 2, Lowest, Highest);
        var height = Math.Clamp(home.Height, lowest, highest);
        var seen = Math.Min(top, height + up) - Math.Max(low, height - up);
        return seen < LeastSeen * (top - low) ? (home, free) : (home with { Distance = distance, Height = height }, (lowest, highest)); // it flies far away: nothing helps
    }

    /// <summary>How fast the camera has to go after it, so that a dash does not leave the middle of the picture by more than a third of the way to its edge.</summary>
    public static double ChaseFor(double speed, double distance, double angle)
    {
        double each = speed / FramesEachSecond, may = MayLag * Aspect * Half(angle) * distance, share = each / (each + may);
        return share <= OwnChase ? -1 : Math.Min(share, FastestChase);
    }

    /// <summary>Half the picture's height, for each metre of distance.</summary>
    public static double Half(double angle) => Math.Tan(angle * Math.PI / 360);

    /// <summary>The share of a body that is in the picture, by its height.</summary>
    public static double Seen(CameraView view, Extent body)
    {
        var up = Half(view.Angle) * Math.Max(0.3, view.Distance - Near * body.Reach);
        return Math.Max(0, Math.Min(body.Top, view.Height + up) - Math.Max(body.Low, view.Height - up)) / Math.Max(0.05, body.Top - body.Low);
    }

    private static double Between(double x, double from, double to, double first, double last) => first + (last - first) * Math.Clamp((x - from) / (to - from), 0, 1);
}
