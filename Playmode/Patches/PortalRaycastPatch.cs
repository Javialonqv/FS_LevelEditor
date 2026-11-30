using HarmonyLib;
using System.Reflection;
using System.Reflection.Emit;
using UnityEngine;

namespace FS_LevelEditor.Playmode.Patches
{
    /// <summary>
    /// Makes the taser (aim laser, auto aim and shooting) the laser traps and the power beams see through world portals, by swapping their Physics.Raycast calls for
    /// PortalPhysics.Raycast (same signature, it just continues the ray out of the exit portal). Only the methods that actually contain such a call are patched.
    /// </summary>
    static class PortalRaycastPatch
    {
        static readonly System.Type[] rayArgs = { typeof(Ray), typeof(RaycastHit).MakeByRefType(), typeof(float), typeof(int) };
        static readonly System.Type[] vectorArgs = { typeof(Vector3), typeof(Vector3), typeof(RaycastHit).MakeByRefType(), typeof(float), typeof(int) };

        // Physics.Raycast overload -> its portal-aware replacement.
        static readonly (MethodInfo original, MethodInfo replacement)[] swaps =
        {
            (AccessTools.Method(typeof(Physics), nameof(Physics.Raycast), rayArgs), AccessTools.Method(typeof(PortalPhysics), nameof(PortalPhysics.Raycast), rayArgs)),
            (AccessTools.Method(typeof(Physics), nameof(Physics.Raycast), vectorArgs), AccessTools.Method(typeof(PortalPhysics), nameof(PortalPhysics.Raycast), vectorArgs)),
        };

        // The game classes whose raycasts go through portals.
        static readonly System.Type[] targetTypes = { typeof(GunController), typeof(Laser_H_Controller), typeof(LightLaserController) };

        /// <summary>
        /// Applied by hand (not with PatchAll) so a failure here can never stop the rest of the patches from being applied.
        /// </summary>
        public static void Apply(Harmony harmony)
        {
            int patched = 0;
            foreach (var method in FindTargetMethods())
            {
                try
                {
                    harmony.Patch(method, transpiler: new HarmonyMethod(typeof(PortalRaycastPatch), nameof(Transpiler)));
                    patched++;
                }
                catch (System.Exception e)
                {
                    Logger.Error($"[PortalRaycastPatch] Couldn't patch {method.DeclaringType?.Name}.{method.Name}: {e.Message}");
                }
            }
            Logger.Log($"[PortalRaycastPatch] The taser and the lasers go through portals ({patched} method(s) patched).");
        }

        static List<MethodBase> FindTargetMethods()
        {
            var targets = new List<MethodBase>();

            try
            {
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

                foreach (var targetType in targetTypes)
                {
                    // The class itself, plus the coroutines inside of it (they're compiled into nested classes).
                    var types = new List<System.Type> { targetType };
                    types.AddRange(targetType.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic));

                    foreach (var type in types)
                    {
                        foreach (var method in type.GetMethods(flags))
                        {
                            if (method.IsAbstract || method.GetMethodBody() == null) continue;

                            if (PatchProcessor.GetOriginalInstructions(method).Any(i => swaps.Any(s => i.Calls(s.original))))
                                targets.Add(method);
                        }
                    }
                }
            }
            catch (System.Exception e)
            {
                // Never let this break the loading of the whole mod.
                Logger.Error("[PortalRaycastPatch] Couldn't find the methods to patch, the taser and lasers won't go through portals: " + e);
            }

            return targets;
        }

        static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            foreach (var instruction in instructions)
            {
                MethodInfo replacement = null;
                foreach (var swap in swaps)
                {
                    if (instruction.Calls(swap.original)) { replacement = swap.replacement; break; }
                }

                yield return replacement != null ? new CodeInstruction(OpCodes.Call, replacement) : instruction;
            }
        }
    }
}
