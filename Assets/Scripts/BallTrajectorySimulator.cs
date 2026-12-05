using System.Collections.Generic;
using UnityEngine;

public struct TrajectorySample
{
    public Vector3 position;
    public Vector3 velocity;
    public float time;
    public bool hasBounced;
}

public static class BallTrajectorySimulator
{
    public static List<TrajectorySample> Simulate(
        Vector3 startPos,
        Vector3 startVel,
        float drag,
        float ballRadius,
        float groundY,
        float bounciness = 0.45f,
        float groundFriction = 0.88f,
        float rollingDeceleration = 2.2f,
        float maxDuration = 6.0f)
    {
        var samples = new List<TrajectorySample>(256);
        float dt = Time.fixedDeltaTime;
        Vector3 pos = startPos;
        Vector3 vel = startVel;
        float elapsed = 0f;
        bool bounced = pos.y <= groundY + ballRadius + 0.01f;

        int steps = Mathf.CeilToInt(maxDuration / dt);
        float minFloorY = groundY + ballRadius;

        for (int i = 0; i < steps; i++)
        {
            Vector3 prevPos = pos;

            // Air & Gravity
            vel += Physics.gravity * dt;
            vel /= (1f + drag * dt);
            pos += vel * dt;
            elapsed += dt;

            // Ground / Turf Bounce & Roll
            if (pos.y <= minFloorY)
            {
                pos.y = minFloorY;
                bounced = true;

                if (vel.y < -0.6f)
                {
                    // Bounce with restitution + horizontal turf friction loss
                    vel.y = -vel.y * bounciness;
                    vel.x *= groundFriction;
                    vel.z *= groundFriction;
                }
                else
                {
                    // Rolling along the turf
                    vel.y = 0f;
                    Vector3 horiz = new Vector3(vel.x, 0f, vel.z);
                    float speed = horiz.magnitude;
                    if (speed > 0.001f)
                    {
                        float newSpeed = Mathf.Max(0f, speed - rollingDeceleration * dt);
                        horiz = horiz.normalized * newSpeed;
                        vel.x = horiz.x;
                        vel.z = horiz.z;
                    }
                }
            }

            samples.Add(new TrajectorySample
            {
                position = pos,
                velocity = vel,
                time = elapsed,
                hasBounced = bounced
            });

            // Stop simulating once the ball comes to rest on the ground
            if (bounced && pos.y <= minFloorY + 0.01f && vel.sqrMagnitude < 0.04f)
                break;
        }

        return samples;
    }
}