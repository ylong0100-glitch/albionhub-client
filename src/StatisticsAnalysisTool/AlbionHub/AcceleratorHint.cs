using Serilog;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;

namespace StatisticsAnalysisTool.AlbionHub;

/// <summary>
/// The game runs, but nothing of it arrives. Usually a game accelerator carries the packets past the network adapters (its
/// "process mode"); in its "route mode" they go through a virtual adapter, where Npcap reads them like anywhere else. This looks
/// for accelerators by the name of their program and says which mode to choose. Only names of running programs are looked at,
/// only while the game's packets are missing, and nothing of it is stored or sent.
/// </summary>
public sealed class AcceleratorHint
{
    internal const string Game = "Albion-Online";

    /// <summary>Loading the game and signing in take a while; before that nothing is missing.</summary>
    internal static readonly TimeSpan Patience = TimeSpan.FromSeconds(60);

    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(15);

    // program names in lower case; a * at the end: any name that begins like this
    private static readonly (string Key, string[] Programs)[] Known =
    [
        ("AH_ACC_UU", ["uu", "uu_ball"]),
        ("AH_ACC_LEIGOD", ["leigod*", "leishensdk"]),
        ("AH_ACC_XUNYOU", ["xunyou*", "xylauncher"]),
        ("AH_ACC_GEARUP", ["gearup*"]),
        ("AH_ACC_EXITLAG", ["exitlag*"]),
        ("AH_ACC_OTHER", ["qiyou*", "baomiao*", "lagofast*", "noping*", "wtfast*"]),
    ];

    private readonly Func<DateTime> _lastPacketUtc;
    private readonly Func<IReadOnlyCollection<string>> _programs;
    private readonly Action<string> _show;
    private DateTime? _gameSinceUtc;

    public AcceleratorHint(Func<DateTime> lastPacketUtc, Action<string> show, Func<IReadOnlyCollection<string>> programs = null)
    {
        _lastPacketUtc = lastPacketUtc;
        _show = show;
        _programs = programs ?? RunningPrograms;
    }

    public async Task WatchAsync()
    {
        while (true)
        {
            await Task.Delay(Interval).ConfigureAwait(false);
            try
            {
                Check(DateTime.UtcNow);
            }
            catch (Exception e)
            {
                Log.Debug(e, "AlbionHub: looking for an accelerator failed");
            }
        }
    }

    /// <summary>Shows the key of the text to show, or an empty one when nothing is missing.</summary>
    internal void Check(DateTime nowUtc)
    {
        if (nowUtc - _lastPacketUtc() < Patience)
        {
            // packets arrive: the names of the programs are not even asked for
            _gameSinceUtc = null;
            _show(string.Empty);
            return;
        }

        var programs = _programs();
        if (!programs.Contains(Game, StringComparer.OrdinalIgnoreCase))
        {
            _gameSinceUtc = null;
            _show(string.Empty);
            return;
        }

        _gameSinceUtc ??= nowUtc;
        _show(nowUtc - _gameSinceUtc.Value < Patience ? string.Empty : Find(programs));
    }

    internal static string Find(IEnumerable<string> programs)
    {
        var names = programs.Select(x => x.ToLowerInvariant()).ToHashSet();
        foreach (var (key, known) in Known)
        {
            if (known.Any(k => k.EndsWith('*') ? names.Any(n => n.StartsWith(k[..^1], StringComparison.Ordinal)) : names.Contains(k)))
            {
                return key;
            }
        }

        return "AH_ACC_NONE";
    }

    private static IReadOnlyCollection<string> RunningPrograms()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    names.Add(process.ProcessName);
                }
                catch (InvalidOperationException)
                {
                    // it has just ended
                }
            }
        }

        return names;
    }
}
