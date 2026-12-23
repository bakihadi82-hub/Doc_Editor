using Avalonia.Animation.Easings;

namespace PdfStudio.App.Motion;

/// <summary>
/// Analytical damped harmonic oscillator easing matching Material 3 Expressive spring physics
/// (m = 1, x(0) = 0, v(0) = 0, target = 1, evaluated over DurationSeconds).
/// </summary>
public sealed class M3SpringEasing : Easing
{
    public double DampingRatio { get; set; } = 0.8;
    public double Stiffness { get; set; } = 380.0;
    public double DurationSeconds { get; set; } = 0.50;

    public M3SpringEasing()
    {
    }

    public M3SpringEasing(double dampingRatio, double stiffness, double durationSeconds)
    {
        DampingRatio = dampingRatio;
        Stiffness = stiffness;
        DurationSeconds = durationSeconds;
    }

    public override double Ease(double progress)
    {
        if (progress <= 0.0)
        {
            return 0.0;
        }

        if (progress >= 1.0)
        {
            return 1.0;
        }

        double duration = DurationSeconds > 0.0 ? DurationSeconds : 0.5;
        double zeta = Math.Max(0.01, DampingRatio);
        double stiffness = Math.Max(1.0, Stiffness);
        double omega0 = Math.Sqrt(stiffness);

        double t = progress * duration;
        double raw = EvaluateDisplacement(t, omega0, zeta);
        double rawEnd = EvaluateDisplacement(duration, omega0, zeta);
        double residual = 1.0 - rawEnd;

        if (Math.Abs(residual) > 1e-6)
        {
            // Smooth C1 Hermite tail fade guarantees Ease(0) == 0, Ease(1) == 1
            // while preserving monotonicity on critically damped / overdamped springs.
            double smooth = progress * progress * (3.0 - 2.0 * progress);
            raw += residual * smooth;
        }

        if (zeta >= 1.0 - 1e-5)
        {
            return Math.Clamp(raw, 0.0, 1.0);
        }

        return raw;
    }

    private static double EvaluateDisplacement(double t, double omega0, double zeta)
    {
        if (Math.Abs(zeta - 1.0) < 1e-5)
        {
            // Critically damped: zero overshoot, strictly monotonic
            double x = omega0 * t;
            return 1.0 - Math.Exp(-x) * (1.0 + x);
        }

        if (zeta < 1.0)
        {
            // Underdamped: natural spring overshoot
            double sqrtTerm = Math.Sqrt(1.0 - zeta * zeta);
            double omegaD = omega0 * sqrtTerm;
            double decay = Math.Exp(-zeta * omega0 * t);
            return 1.0 - decay * (Math.Cos(omegaD * t) + (zeta / sqrtTerm) * Math.Sin(omegaD * t));
        }

        // Overdamped: zero overshoot
        double s = Math.Sqrt(zeta * zeta - 1.0);
        double r1 = -omega0 * (zeta - s);
        double r2 = -omega0 * (zeta + s);
        return 1.0 - (r2 * Math.Exp(r1 * t) - r1 * Math.Exp(r2 * t)) / (r2 - r1);
    }
}

/// <summary>
/// Official Material 3 Expressive spring physics tokens.
/// Source: https://m3.material.io/styles/motion/overview/specs
/// </summary>
public static class M3MotionTokens
{
    public static TimeSpan SpatialFastDuration { get; } = TimeSpan.FromMilliseconds(350);
    public static TimeSpan SpatialDefaultDuration { get; } = TimeSpan.FromMilliseconds(500);
    public static TimeSpan SpatialSlowDuration { get; } = TimeSpan.FromMilliseconds(650);

    public static TimeSpan EffectsFastDuration { get; } = TimeSpan.FromMilliseconds(150);
    public static TimeSpan EffectsDefaultDuration { get; } = TimeSpan.FromMilliseconds(200);
    public static TimeSpan EffectsSlowDuration { get; } = TimeSpan.FromMilliseconds(300);

    // Spatial springs (movement, panels, popovers, shape/corner-radius morphs)
    public static M3SpringEasing SpatialFast { get; } = new(dampingRatio: 0.6, stiffness: 800.0, durationSeconds: 0.35);
    public static M3SpringEasing SpatialDefault { get; } = new(dampingRatio: 0.8, stiffness: 380.0, durationSeconds: 0.50);
    public static M3SpringEasing SpatialSlow { get; } = new(dampingRatio: 0.8, stiffness: 200.0, durationSeconds: 0.65);

    // Effects springs (color & opacity — critically damped, zero overshoot)
    public static M3SpringEasing EffectsFast { get; } = new(dampingRatio: 1.0, stiffness: 3800.0, durationSeconds: 0.15);
    public static M3SpringEasing EffectsDefault { get; } = new(dampingRatio: 1.0, stiffness: 1600.0, durationSeconds: 0.20);
    public static M3SpringEasing EffectsSlow { get; } = new(dampingRatio: 1.0, stiffness: 800.0, durationSeconds: 0.30);
}

public static class M3MotionSettings
{
    /// <summary>
    /// When true, GPU composition entrance animations and implicit offset transitions are bypassed.
    /// </summary>
    public static bool ReduceMotion { get; set; }
}
