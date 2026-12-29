using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace CKFCyberwareMarket;

// This file contains only ImplantModel.ImplantTypeId keys, grouped by campaign.
internal sealed class Bookmarks
{
    private readonly string path;
    private readonly Dictionary<string, Dictionary<long, int>> campaigns;

    internal Bookmarks(string path)
    {
        this.path = path;
        campaigns = File.Exists(path)
            ? JsonSerializer.Deserialize<Dictionary<string, Dictionary<long, int>>>(File.ReadAllText(path))
                ?? throw new InvalidDataException("Empty bookmark document")
            : new();
    }

    internal int Get(string campaign, long implant) =>
        campaign != null && campaigns.TryGetValue(campaign, out var entries)
            && entries.TryGetValue(implant, out int index) ? index : 0;

    internal void Cycle(string campaign, long implant, IReadOnlyList<int> colors)
    {
        if (string.IsNullOrWhiteSpace(campaign) || implant <= 0 || colors.Count == 0)
            throw new ArgumentException("Missing campaign, implant or bookmark colors");

        int current = Get(campaign, implant);
        int next = colors[0];
        for (int i = 0; i < colors.Count; i++)
            if (colors[i] == current)
                next = i + 1 == colors.Count ? 0 : colors[i + 1];

        var updated = campaigns.TryGetValue(campaign, out var existing)
            ? new Dictionary<long, int>(existing) : new();
        if (next == 0) updated.Remove(implant);
        else updated[implant] = next;

        var document = new Dictionary<string, Dictionary<long, int>>(campaigns);
        if (updated.Count == 0) document.Remove(campaign);
        else document[campaign] = updated;

        string temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(document));
        File.Move(temp, path, true);
        campaigns[campaign] = updated;
    }
}
