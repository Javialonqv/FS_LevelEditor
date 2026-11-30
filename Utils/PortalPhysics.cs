using UnityEngine;

namespace FS_LevelEditor
{
    /// <summary>
    /// Raycasts that go THROUGH world portals: when the ray reaches the opening of a linked portal before it hits anything, it continues from the exit
    /// portal (rotated like the player is). The game's own Physics.Raycast calls in the taser are redirected here (see PortalRaycastPatch), so aiming,
    /// auto aim and shooting work through portals. The returned hit is the REAL hit (collider, point, normal) on the other side.
    /// </summary>
    public static class PortalPhysics
    {
        const int MaxPortalsPerRay = 4;

        public static bool Raycast(Ray ray, out RaycastHit hit, float maxDistance, int layerMask)
        {
            return Raycast(ray.origin, ray.direction, out hit, maxDistance, layerMask);
        }

        public static bool Raycast(Vector3 origin, Vector3 direction, out RaycastHit hit, float maxDistance, int layerMask)
        {
            return Trace(origin, direction, out hit, maxDistance, layerMask, null);
        }

        /// <summary>
        /// Same as Raycast, but also gives the straight pieces the ray is made of: [start, end] pairs, one more for every portal it went through
        /// (start -> portal, exit -> next portal / hit point...).
        /// </summary>
        public static bool Trace(Vector3 origin, Vector3 direction, out RaycastHit hit, float maxDistance, int layerMask, List<(Vector3 start, Vector3 end)> segments)
        {
            Vector3 dir = direction.normalized;
            float remaining = maxDistance;
            float travelled = 0f;
            bool anyHit;

            for (int crossings = 0; ; crossings++)
            {
                anyHit = Physics.Raycast(origin, dir, out hit, remaining, layerMask);

                if (crossings < MaxPortalsPerRay && WorldPortal.All.Count > 0)
                {
                    // A portal only counts if nothing solid is in front of it (the wall it's on is right behind it, hence the small margin).
                    float limit = anyHit ? hit.distance + 0.03f : remaining;
                    if (FindCrossing(origin, dir, limit, out WorldPortal portal, out float t))
                    {
                        Vector3 entry = origin + dir * t;
                        segments?.Add((origin, entry));

                        Matrix4x4 map = portal.linked.UnitMatrix * WorldPortalManager.Flip * portal.UnitMatrix.inverse;
                        Quaternion delta = portal.linked.transform.rotation * Quaternion.Euler(0f, 180f, 0f) * Quaternion.Inverse(portal.transform.rotation);

                        origin = map.MultiplyPoint3x4(entry) + portal.linked.Normal * 0.003f;
                        dir = (delta * dir).normalized;
                        remaining -= t;
                        travelled += t;
                        continue;
                    }
                }

                break;
            }

            if (anyHit)
            {
                hit.distance += travelled;
                segments?.Add((origin, hit.point));
            }
            else
            {
                segments?.Add((origin, origin + dir * remaining));
            }

            return anyHit;
        }

        /// <summary>
        /// Cheap check (no physics): can this ray reach a linked portal opening within "maxDistance"?
        /// </summary>
        public static bool AnyCrossing(Vector3 origin, Vector3 direction, float maxDistance)
        {
            return WorldPortal.All.Count > 0 && FindCrossing(origin, direction.normalized, maxDistance, out _, out _);
        }

        /// <summary>
        /// The first linked portal opening the ray goes into, within "maxDistance".
        /// </summary>
        static bool FindCrossing(Vector3 origin, Vector3 dir, float maxDistance, out WorldPortal found, out float foundT)
        {
            found = null;
            foundT = float.MaxValue;

            foreach (var portal in WorldPortal.All)
            {
                if (!portal.portalEnabled || portal.linked == null || !portal.linked.portalEnabled) continue;

                Vector3 normal = portal.Normal;
                float facing = Vector3.Dot(normal, dir);
                if (facing > -0.0001f) continue; // Moving away or parallel, it can only be entered from the front.

                float side = Vector3.Dot(normal, origin - portal.transform.position);
                float t;
                if (side < -0.001f)
                {
                    // Behind it already: only fine when it's the player's own muzzle that got ahead of the camera, then it counts as going in right here.
                    if (!portal.IsPartlyThrough(origin) || foundT <= 0f) continue;
                    t = 0f;
                }
                else
                {
                    t = side / -facing;
                    if (t < 0f || t > maxDistance || t >= foundT) continue;

                    Vector3 local = portal.transform.InverseTransformPoint(origin + dir * t);
                    if (Mathf.Abs(local.x) > 0.5f || Mathf.Abs(local.y) > 0.5f) continue;
                }

                found = portal;
                foundT = t;
            }

            return found != null;
        }
    }
}
