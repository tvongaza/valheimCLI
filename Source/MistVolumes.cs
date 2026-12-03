#nullable enable
using System.Collections.Generic;

namespace valheimCLI
{
    /// <summary>
    /// Switches Mistlands mist volumes off and back on through the <c>Mister</c> component alone (valheimCLI #19).
    /// The game draws mist from the volumes in <c>Mister.m_instances</c> (<c>Mister.GetMisters()</c>), which
    /// <c>Mister.OnEnable</c>/<c>OnDisable</c> keep, so <c>enabled</c> is the game's own switch for one volume; the
    /// game itself never disables it. GameObjects are never deactivated, and objects inactive in the hierarchy (the
    /// ZNetView copies a location or dungeon room instance keeps, a mod's prefab templates) are never touched.
    /// Deactivating every Mister GameObject found with <c>FindObjectsInactive.Include</c> left
    /// <c>ZNetScene.RemoveObjects</c> throwing every frame once the player left the Mistlands. This helper compiles
    /// against a test double that has no <c>gameObject</c>, which pins that.
    /// </summary>
    public static class MistVolumes
    {
        /// <summary>Switch every registered volume off; returns the volumes this call switched.</summary>
        public static List<Mister> Off()
        {
            // A copy: each OnDisable removes its volume from the game's live list.
            List<Mister> live = new List<Mister>(Mister.GetMisters());
            List<Mister> switched = new List<Mister>();
            foreach (Mister volume in live)
            {
                if (volume == null || !volume.enabled) continue;
                volume.enabled = false;
                switched.Add(volume);
            }
            return switched;
        }

        /// <summary>
        /// Switch the given volumes' components back on; destroyed ones are skipped. Returns how many are registered
        /// again (a volume whose object is inactive now gets its flag back and registers when the game activates it).
        /// </summary>
        public static int On(IEnumerable<Mister> volumes)
        {
            int registered = 0;
            foreach (Mister volume in volumes)
            {
                if (volume == null || volume.enabled) continue;
                volume.enabled = true;
                if (volume.isActiveAndEnabled) registered++;
            }
            return registered;
        }
    }
}
