using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using valheimCLI;
using Xunit;

namespace valheimCLI.Tests
{

// valheimCLI #19: cli_mist off deactivated every Mister GameObject (FindObjectsInactive.Include), and on Valheim 1.0.31
// ZNetScene.RemoveObjects then threw a NullReferenceException every frame once the player teleported away from the
// Mistlands. Mist is now switched with the Mister component's own enabled flag, on registered volumes only.
public class MistVolumesTests
{
    private static Mister[] Registered(int count)
    {
        Mister.m_instances.Clear();
        return Enumerable.Range(0, count).Select(_ => new Mister()).ToArray();
    }

    [Fact]
    public void OffSwitchesEveryRegisteredVolumeAndOnlyThose()
    {
        Mister[] live = Registered(3);
        Mister inactiveCopy = new Mister(active: false); // e.g. a ZNetView copy inside a location instance.

        List<Mister> switched = MistVolumes.Off();

        Assert.Equal(live, switched);
        Assert.Empty(Mister.m_instances);
        Assert.All(live, volume => Assert.False(volume.enabled));
        Assert.True(inactiveCopy.enabled);
        Assert.Empty(MistVolumes.Off());
    }

    [Fact]
    public void OnReEnablesSwitchedVolumesAndCountsOnlyThoseRegisteredAgain()
    {
        Mister[] live = Registered(3);
        MistVolumes.Off();
        live[2].Active = false; // Its parent was deactivated meanwhile: the flag returns, registration waits.

        Assert.Equal(2, MistVolumes.On(live));
        Assert.All(live, volume => Assert.True(volume.enabled));
        Assert.Equal(live.Take(2), Mister.m_instances);
        Assert.Equal(0, MistVolumes.On(live));
    }

    [Fact]
    public void OnSkipsVolumesDestroyedMeanwhile()
    {
        Mister[] live = Registered(2);
        List<Mister> switched = MistVolumes.Off();
        live[0].Destroyed = true;

        Assert.Equal(1, MistVolumes.On(switched));
        Assert.False(live[0].enabled);
        Assert.True(live[1].enabled);
    }

    [Fact]
    public void NoSourceDeactivatesOrScansInactiveMisterObjects()
    {
        // MistVolumes compiles against a double without gameObject. No other source finds Mister objects on inactive
        // GameObjects (the old FindObjectsInactive.Include + gameObject.SetActive path) or edits m_instances.
        Regex forbidden = new Regex(@"FindObjects\w*<Mister>\(\s*FindObjectsInactive\.Include|GetComponents?(InChildren)?<Mister>|Mister\.m_instances");
        foreach (string root in new[] { "Source", "Packs", "Toolkit", "CLI" }.Where(dir => Directory.Exists(RepoPaths.Of(dir))))
            foreach (string file in Directory.EnumerateFiles(RepoPaths.Of(root), "*.cs", SearchOption.AllDirectories))
            {
                string relative = RepoPaths.Relative(file);
                if (relative.Split('/').Any(part => part is "obj" or "bin") || relative == "Source/MistVolumes.cs") continue;
                Assert.False(forbidden.IsMatch(File.ReadAllText(file)), relative + " reaches Mister volumes outside MistVolumes");
            }
        string command = File.ReadAllText(RepoPaths.Of("Packs/Standard/CustomCommands.cs"));
        Assert.Contains("MistVolumes.On(UnityEngine.Object.FindObjectsByType<Mister>(FindObjectsInactive.Exclude", command);
        Assert.Contains("MistVolumes.Off().Count", command);
        string review = File.ReadAllText(RepoPaths.Of("Packs/Observe/ReviewState.cs"));
        Assert.Contains("MistVolumes.Off()", review);
        Assert.Contains("MistVolumes.On(snapshot.Mist)", review);
    }
}

}

// Minimal seam for the game's Mister (a MonoBehaviour): Behaviour.enabled with Mister.OnEnable/OnDisable's registration
// in m_instances (callbacks only while the object is active), isActiveAndEnabled, and Unity's fake-null for a destroyed
// object. No gameObject, on purpose (#19).
public sealed class Mister
{
    public static List<Mister> m_instances = new List<Mister>();
    private bool isEnabled;
    private bool active;
    public bool Destroyed;

    public Mister(bool active = true)
    {
        this.active = active;
        enabled = true;
    }

    public static List<Mister> GetMisters() => m_instances;

    public bool Active
    {
        get => active;
        set
        {
            if (value == active) return;
            active = value;
            if (!isEnabled) return;
            if (value) m_instances.Add(this); else m_instances.Remove(this);
        }
    }

    public bool isActiveAndEnabled => active && isEnabled;

    public bool enabled
    {
        get => isEnabled;
        set
        {
            if (Destroyed) throw new System.InvalidOperationException("MissingReferenceException");
            if (value == isEnabled) return;
            isEnabled = value;
            if (!active) return;
            if (value) m_instances.Add(this); else m_instances.Remove(this);
        }
    }

    public static bool operator ==(Mister? a, Mister? b)
    {
        bool aNull = a is null || a.Destroyed, bNull = b is null || b.Destroyed;
        if (aNull || bNull) return aNull && bNull;
        return ReferenceEquals(a, b);
    }

    public static bool operator !=(Mister? a, Mister? b) => !(a == b);
    public override bool Equals(object? obj) => ReferenceEquals(this, obj);
    public override int GetHashCode() => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this);
}
