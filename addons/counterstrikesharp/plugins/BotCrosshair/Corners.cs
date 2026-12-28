using System.Numerics;

namespace BotCrosshair;

internal static class Corners
{
    // Only search around a predicted threat, then refine the nearest edge.
    public static Vector3? Find(Vector3 eye, float heading, Func<Vector3, float> trace)
    {
        const float range = 640f;
        float Sample(float yaw)
        {
            float radians = yaw * MathF.PI / 180f;
            return trace(eye + new Vector3(MathF.Cos(radians), MathF.Sin(radians), 0f) * range) * range;
        }

        float closest = float.PositiveInfinity;
        float wall = 0f, opening = 0f;
        float previous = Sample(heading - 24f);
        for (int offset = -16; offset <= 24; offset += 8)
        {
            float yaw = heading + offset;
            float depth = Sample(yaw);
            float near = MathF.Min(previous, depth);
            float far = MathF.Max(previous, depth);
            if (near >= 45f && near <= 310f && far - near >= 145f && far >= near * 1.8f)
            {
                float score = near + MathF.Abs(offset - 4) * 5f;
                if (score < closest)
                {
                    closest = score;
                    wall = previous < depth ? yaw - 8f : yaw;
                    opening = previous < depth ? yaw : yaw - 8f;
                }
            }
            previous = depth;
        }
        if (!float.IsFinite(closest)) return null;

        float wallDepth = Sample(wall);
        for (int i = 0; i < 5; i++)
        {
            float middle = (wall + opening) * 0.5f;
            float depth = Sample(middle);
            if (depth > wallDepth + 90f) opening = middle;
            else
            {
                wall = middle;
                wallDepth = depth;
            }
        }
        // Put the crosshair just on the open side of the edge.
        // Aiming at the last blocked ray points straight into the wall.
        float angle = (opening + MathF.Sign(opening-wall)*1.25f) * MathF.PI / 180f;
        Vector3 point = eye + new Vector3(MathF.Cos(angle),MathF.Sin(angle),0f) * (wallDepth+16f);
        return trace(point)>=0.98f ? point : null;
    }
}
