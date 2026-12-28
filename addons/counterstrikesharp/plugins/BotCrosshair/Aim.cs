using System.Numerics;

namespace BotCrosshair;

internal readonly record struct Aim(float Pitch, float Yaw)
{
    public static float Wrap(float angle) => MathF.IEEERemainder(angle, 360f);

    public static Aim Toward(Vector3 delta)
    {
        const float degrees = 180f / MathF.PI;
        float distance = MathF.Sqrt(delta.X * delta.X + delta.Y * delta.Y);
        return new(-MathF.Atan2(delta.Z, distance) * degrees, MathF.Atan2(delta.Y, delta.X) * degrees);
    }

    public Vector2 OffsetTo(Aim target) => new(target.Pitch - Pitch, Wrap(target.Yaw - Yaw));

    public Aim Advance(Aim target, float dt, bool checkingCorner, ref Vector2 velocity,
        float speedLimit = 0, float accelerationLimit = 0)
    {
        Vector2 error = OffsetTo(target);
        float distance = error.Length();
        // Ignore tiny changes in the same held angle. They are especially
        // visible when the bot is standing still and scanning an entrance.
        if (checkingCorner && distance < 0.24f)
        {
            velocity = Vector2.Zero;
            return this;
        }
        if (distance < 0.03f)
        {
            velocity = Vector2.Zero;
            return target;
        }

        // Decelerate into the target. Limit the total angular speed, including diagonal turns.
        float maxSpeed = speedLimit > 0 ? speedLimit : checkingCorner ? 135f : 330f;
        float acceleration = accelerationLimit > 0 ? accelerationLimit : checkingCorner ? 900f : 2400f;
        float speed = MathF.Min(maxSpeed, MathF.Sqrt(2f * acceleration * distance));
        Vector2 change = error * (speed / distance) - velocity;
        float maxChange = acceleration * dt;
        if (change.LengthSquared() > maxChange * maxChange)
            change = Vector2.Normalize(change) * maxChange;
        velocity += change;
        Vector2 step = velocity * dt;
        if (Vector2.Dot(step, error) >= distance * distance)
        {
            velocity = Vector2.Zero;
            return target;
        }
        return new(Math.Clamp(Pitch + step.X, -89f, 89f), Wrap(Yaw + step.Y));
    }
}
