using System.Text.RegularExpressions;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace QuickWheel.Core;

/// <summary>
/// Manages scanning and automated row selection on FFXIV's native "TeleportHousingFriend"
/// (Estate Teleportation) addon for the Dedicated Friend Atlas 2-Ring wheel.
/// </summary>
public sealed class FriendEstateBridge : IDisposable
{
    private const string AddonName = "TeleportHousingFriend";

    private enum PendingMode
    {
        None = 0,
        ScanOnly = 1,
        ScanAndTeleportRow = 2,
        PassiveObserve = 3,
        WaitAfterClick = 4,
    }

    private readonly IClientState _clientState;
    private readonly ICondition _condition;
    private readonly IGameGui _gameGui;
    private readonly IFramework _framework;
    private readonly IChatGui _chatGui;
    private readonly IPluginLog _log;
    private readonly Action _saveConfig;

    private PendingMode _mode = PendingMode.None;
    private AtlasFriendEntry? _activeFriend;
    private int _targetRowIndex = -1;
    private string _targetEstateType = string.Empty;
    private string _targetAddress = string.Empty;
    private DateTime _startedUtc;
    private int _readyStableTicks;
    private volatile bool _disposed;

    // Sequential queue for "Scan All" in Settings
    private readonly Queue<AtlasFriendEntry> _scanQueue = new();

    public bool IsBusy => _mode != PendingMode.None || _scanQueue.Count > 0;
    public string StatusMessage { get; private set; } = string.Empty;

    public FriendEstateBridge(
        IClientState clientState,
        ICondition condition,
        IGameGui gameGui,
        IFramework framework,
        IChatGui chatGui,
        IPluginLog log,
        Action saveConfig)
    {
        _clientState = clientState;
        _condition = condition;
        _gameGui = gameGui;
        _framework = framework;
        _chatGui = chatGui;
        _log = log;
        _saveConfig = saveConfig;

        _framework.Update += OnFrameworkUpdate;
    }

    public void ScanSingleFriend(AtlasFriendEntry friend)
    {
        if (friend.ContentId == 0 || !_clientState.IsLoggedIn)
            return;

        if (!CanOpenEstateDialog(out string reason))
        {
            StatusMessage = reason;
            _chatGui.PrintError($"[QuickWheel] {reason}");
            return;
        }

        _scanQueue.Clear();
        BeginOperation(PendingMode.ScanOnly, friend, -1, string.Empty, string.Empty);
    }

    public void ScanAllFriends(IReadOnlyList<AtlasFriendEntry> friends, Func<AtlasFriendEntry, bool>? isAvailableOnCurrentWorld = null)
    {
        if (friends.Count == 0 || !_clientState.IsLoggedIn)
            return;

        if (!CanOpenEstateDialog(out string reason))
        {
            StatusMessage = reason;
            _chatGui.PrintError($"[QuickWheel] {reason}");
            return;
        }

        _scanQueue.Clear();
        int skippedCrossWorld = 0;
        foreach (var f in friends)
        {
            if (f.ContentId == 0)
                continue;
            if (isAvailableOnCurrentWorld != null && !isAvailableOnCurrentWorld(f))
            {
                skippedCrossWorld++;
                continue;
            }
            _scanQueue.Enqueue(f);
        }

        if (_scanQueue.Count > 0)
        {
            StartNextQueuedScan();
        }
        else if (skippedCrossWorld > 0)
        {
            StatusMessage = $"Skipped {skippedCrossWorld} friend(s) on another world/region.";
        }
    }

    /// <summary>
    /// Opens the friend's Estate Teleportation dialog and passively caches the rows if they haven't been scanned yet.
    /// </summary>
    public void OpenAndObserveFriend(AtlasFriendEntry friend)
    {
        if (friend.ContentId == 0 || !_clientState.IsLoggedIn)
            return;

        if (!CanOpenEstateDialog(out string reason))
        {
            _chatGui.PrintError($"[QuickWheel] {reason}");
            return;
        }

        _scanQueue.Clear();
        BeginOperation(PendingMode.PassiveObserve, friend, -1, string.Empty, string.Empty);
    }

    /// <summary>
    /// Opens the friend's Estate Teleportation silently in the background, auto-selects the matching
    /// estate row (Apartments / Private Estate), refreshes cache, and closes the dialog automatically.
    /// </summary>
    public void ExecuteFriendEstate(AtlasFriendEntry friend, CachedFriendEstate estate)
    {
        if (friend.ContentId == 0 || !_clientState.IsLoggedIn)
            return;

        if (!CanOpenEstateDialog(out string reason))
        {
            _chatGui.PrintError($"[QuickWheel] {reason}");
            return;
        }

        _scanQueue.Clear();
        BeginOperation(PendingMode.ScanAndTeleportRow, friend, estate.RowIndex, estate.EstateType, estate.Address);
    }

    private void StartNextQueuedScan()
    {
        while (_scanQueue.Count > 0)
        {
            var next = _scanQueue.Dequeue();
            if (next.ContentId != 0)
            {
                BeginOperation(PendingMode.ScanOnly, next, -1, string.Empty, string.Empty);
                return;
            }
        }

        StatusMessage = "Finished scanning all friend estates.";
    }

    private void BeginOperation(PendingMode mode, AtlasFriendEntry friend, int rowIdx, string estateType, string address)
    {
        _mode = mode;
        _activeFriend = friend;
        _targetRowIndex = rowIdx;
        _targetEstateType = estateType;
        _targetAddress = address;
        _startedUtc = DateTime.UtcNow;
        _readyStableTicks = 0;

        string display = string.IsNullOrWhiteSpace(friend.Label) ? friend.Name : friend.Label;
        StatusMessage = mode == PendingMode.ScanOnly
            ? $"Scanning {display}'s estates..."
            : $"Teleporting to {display}...";

        _ = _framework.RunOnTick(() =>
        {
            if (_disposed)
                return;
            try
            {
                if (!OpenFriendEstateUnsafe(friend.ContentId))
                {
                    _chatGui.PrintError($"[QuickWheel] Failed to open Estate Teleportation for \"{display}\".");
                    FinishCurrentOperation();
                }
            }
            catch (Exception ex)
            {
                _log.Warning(ex, "QuickWheel: Failed to trigger OpenFriendEstateTeleportation for {Cid}.", friend.ContentId);
                FinishCurrentOperation();
            }
        });
    }

    private void OnFrameworkUpdate(IFramework framework)
    {
        if (_disposed || _mode == PendingMode.None || _activeFriend == null)
            return;

        // Safety timeout (if friend has no estate, privacy disabled, or cross-world)
        if (_mode == PendingMode.WaitAfterClick)
        {
            HandleWaitAfterClickTickUnsafe();
            return;
        }

        if ((DateTime.UtcNow - _startedUtc).TotalSeconds > 2.6)
        {
            string display = string.IsNullOrWhiteSpace(_activeFriend.Label) ? _activeFriend.Name : _activeFriend.Label;
            if (_mode == PendingMode.ScanOnly)
                StatusMessage = $"{display}: no accessible estates found (or teleport permission disabled).";
            RestoreAddonAlphaIfVisibleUnsafe(closeIfScanOnly: _mode == PendingMode.ScanOnly);
            FinishCurrentOperation();
            return;
        }

        try
        {
            ProcessAddonTickUnsafe();
        }
        catch (Exception ex)
        {
            _log.Warning(ex, "QuickWheel: Error processing TeleportHousingFriend addon.");
            FinishCurrentOperation();
        }
    }

    private unsafe void ProcessAddonTickUnsafe()
    {
        var addon = _gameGui.GetAddonByName<AtkUnitBase>(AddonName, 1);
        if (addon == null || !addon->IsVisible || !addon->IsReady)
            return;

        // Minimize visual flash when operating automatically (ScanOnly or ScanAndTeleportRow)
        if (_mode is PendingMode.ScanOnly or PendingMode.ScanAndTeleportRow && addon->RootNode != null)
            addon->RootNode->SetAlpha(0);

        var rows = ReadEstateRowsFromAddon(addon);
        if (rows.Count == 0)
        {
            // Give the server response & list renderer a few frames to populate
            return;
        }

        _readyStableTicks++;
        if (_readyStableTicks < 2)
            return;

        // Update friend's cached estates and persist
        var friend = _activeFriend!;
        friend.CachedEstates = rows;
        _saveConfig();

        string display = string.IsNullOrWhiteSpace(friend.Label) ? friend.Name : friend.Label;

        if (_mode == PendingMode.PassiveObserve)
        {
            StatusMessage = $"Cached {rows.Count} estate(s) for {display}.";
            FinishCurrentOperation();
            return;
        }

        if (_mode == PendingMode.ScanOnly)
        {
            StatusMessage = $"{display}: found {rows.Count} estate(s).";
            addon->Close(true);
            FinishCurrentOperation();
            return;
        }

        if (_mode == PendingMode.ScanAndTeleportRow)
        {
            int matchedIdx = MatchDesiredRow(rows, _targetRowIndex, _targetEstateType, _targetAddress);
            var listComp = FindFirstComponentList(addon);
            if (matchedIdx < 0 || listComp == null)
            {
                // Estates changed; reveal window so player can pick manually instead of clicking wrong row
                if (addon->RootNode != null)
                    addon->RootNode->SetAlpha(255);
                _chatGui.Print($"[QuickWheel] {display}'s estate list changed and has been updated. Please select your destination.");
                FinishCurrentOperation();
                return;
            }

            _log.Debug("QuickWheel: Dispatching ListItemClick on TeleportHousingFriend for {Friend} row {Row} ({Type}).",
                display, matchedIdx, rows[matchedIdx].EstateType);

            listComp->SelectItem(matchedIdx, false);
            listComp->DispatchItemEvent(matchedIdx, AtkEventType.ListItemClick);

            StatusMessage = $"Teleporting to {display} ({rows[matchedIdx].ShortLabel}).";
            _mode = PendingMode.WaitAfterClick;
            _startedUtc = DateTime.UtcNow;
            return;
        }
    }

    private unsafe void HandleWaitAfterClickTickUnsafe()
    {
        var addon = _gameGui.GetAddonByName<AtkUnitBase>(AddonName, 1);
        if (addon == null || !addon->IsVisible)
        {
            // FFXIV cleanly closed TeleportHousingFriend and started casting Teleport!
            FinishCurrentOperation();
            return;
        }

        // If the window is still open after 450ms (e.g., player couldn't teleport), restore visibility safely
        if ((DateTime.UtcNow - _startedUtc).TotalMilliseconds >= 450)
        {
            if (addon->RootNode != null)
                addon->RootNode->SetAlpha(255);
            FinishCurrentOperation();
        }
    }

    private void FinishCurrentOperation()
    {
        _mode = PendingMode.None;
        _activeFriend = null;
        _targetRowIndex = -1;
        _targetEstateType = string.Empty;
        _targetAddress = string.Empty;
        _readyStableTicks = 0;

        if (!_disposed && _scanQueue.Count > 0)
        {
            // Small breath before scanning next friend so FFXIV finishes closing the previous addon cleanly
            _ = Task.Run(async () =>
            {
                await Task.Delay(260).ConfigureAwait(false);
                if (_disposed)
                    return;
                _ = _framework.RunOnTick(() =>
                {
                    if (!_disposed && _mode == PendingMode.None && _scanQueue.Count > 0)
                        StartNextQueuedScan();
                });
            });
        }
    }

    private bool CanOpenEstateDialog(out string reason)
    {
        reason = string.Empty;
        if (!_clientState.IsLoggedIn) { reason = "Character is not logged in."; return false; }
        if (_clientState.IsGPosing) { reason = "Cannot teleport while inside GPose."; return false; }
        if (_condition[ConditionFlag.InCombat]) { reason = "Cannot teleport while in combat."; return false; }
        if (_condition[ConditionFlag.BoundByDuty] || _condition[ConditionFlag.BoundByDuty56]) { reason = "Cannot teleport while inside a duty."; return false; }
        if (_condition[ConditionFlag.BetweenAreas] || _condition[ConditionFlag.BetweenAreas51] ||
            _condition[ConditionFlag.OccupiedInCutSceneEvent] || _condition[ConditionFlag.WatchingCutscene])
        {
            reason = "Cannot teleport during area transitions or cutscenes.";
            return false;
        }
        return true;
    }

    private static unsafe bool OpenFriendEstateUnsafe(ulong contentId)
    {
        var agent = AgentFriendlist.Instance();
        if (agent == null)
            return false;

        agent->OpenFriendEstateTeleportation(contentId);
        return true;
    }

    private static unsafe List<CachedFriendEstate> ReadEstateRowsFromAddon(AtkUnitBase* addon)
    {
        var result = new List<CachedFriendEstate>();
        var listComp = FindFirstComponentList(addon);
        if (listComp == null || listComp->ListLength <= 0 || listComp->ItemRendererList == null)
            return result;

        int count = Math.Min(listComp->ListLength, 12);
        var rowTexts = new List<string>(6);

        for (int i = 0; i < count; i++)
        {
            var item = listComp->ItemRendererList[i];
            var renderer = item.AtkComponentListItemRenderer;
            if (renderer == null)
                continue;

            rowTexts.Clear();
            CollectVisibleTextNodes(&renderer->AtkComponentButton.AtkComponentBase.UldManager, rowTexts);
            if (rowTexts.Count == 0)
                continue;

            string estateType = string.Empty;
            string address = string.Empty;
            uint gilCost = 0;

            foreach (var txt in rowTexts)
            {
                string clean = txt.Trim();
                if (string.IsNullOrEmpty(clean))
                    continue;

                if (TryParseGilString(clean, out uint parsedGil))
                {
                    gilCost = parsedGil;
                }
                else if (clean.Contains("Ward", StringComparison.OrdinalIgnoreCase) ||
                         clean.Contains("Plot", StringComparison.OrdinalIgnoreCase) ||
                         clean.Contains("Room", StringComparison.OrdinalIgnoreCase) ||
                         clean.Contains("Wing", StringComparison.OrdinalIgnoreCase) ||
                         clean.Contains("Mist", StringComparison.OrdinalIgnoreCase) ||
                         clean.Contains("Shirogane", StringComparison.OrdinalIgnoreCase) ||
                         clean.Contains("Goblet", StringComparison.OrdinalIgnoreCase) ||
                         clean.Contains("Lavender", StringComparison.OrdinalIgnoreCase) ||
                         clean.Contains("Empyreum", StringComparison.OrdinalIgnoreCase))
                {
                    address = clean;
                }
                else if (string.IsNullOrEmpty(estateType))
                {
                    estateType = clean;
                }
            }

            if (string.IsNullOrEmpty(estateType) && rowTexts.Count > 0)
                estateType = rowTexts[0];
            if (string.IsNullOrEmpty(address) && rowTexts.Count > 1)
                address = rowTexts[1];

            if (string.IsNullOrWhiteSpace(estateType) && string.IsNullOrWhiteSpace(address))
                continue;

            result.Add(new CachedFriendEstate
            {
                RowIndex = i,
                EstateType = estateType,
                Address = address,
                District = ExtractDistrict(address),
                GilCost = gilCost,
            });
        }

        return result;
    }

    private static unsafe AtkComponentList* FindFirstComponentList(AtkUnitBase* addon)
    {
        var uld = &addon->UldManager;
        if (uld->NodeList == null || uld->NodeListCount == 0)
            return null;

        for (int i = 0; i < uld->NodeListCount; i++)
        {
            var node = uld->NodeList[i];
            if (node == null || (int)node->Type < 1000)
                continue;

            var compNode = node->GetAsAtkComponentNode();
            if (compNode == null || compNode->Component == null)
                continue;

            if (compNode->Component->GetComponentType() == ComponentType.List)
                return (AtkComponentList*)compNode->Component;
        }

        return null;
    }

    private static unsafe void CollectVisibleTextNodes(AtkUldManager* uld, List<string> output)
    {
        if (uld == null || uld->NodeList == null || uld->NodeListCount == 0)
            return;

        for (int i = 0; i < uld->NodeListCount; i++)
        {
            var node = uld->NodeList[i];
            if (node == null || !node->IsVisible())
                continue;

            if (node->Type == NodeType.Text)
            {
                var textNode = node->GetAsAtkTextNode();
                if (textNode != null)
                {
                    string s = textNode->NodeText.ToString().Trim();
                    if (!string.IsNullOrEmpty(s))
                        output.Add(s);
                }
            }
        }
    }

    private static bool TryParseGilString(string text, out uint gil)
    {
        gil = 0;
        // Strip commas, spaces, and FFXIV special Gil glyph characters; check if pure numeric
        string digits = Regex.Replace(text, @"[^\d]", string.Empty);
        if (digits.Length == 0 || digits.Length > 6)
            return false;

        // Avoid mistaking "Plot 60, 13th Ward" for Gil — Gil string has almost no letters
        int letters = 0;
        foreach (char c in text)
            if (char.IsLetter(c)) letters++;
        if (letters > 3)
            return false;

        return uint.TryParse(digits, out gil);
    }

    private static string ExtractDistrict(string address)
    {
        if (string.IsNullOrWhiteSpace(address))
            return string.Empty;

        if (address.Contains("Mist", StringComparison.OrdinalIgnoreCase)) return "Mist";
        if (address.Contains("Lavender", StringComparison.OrdinalIgnoreCase)) return "Lavender Beds";
        if (address.Contains("Goblet", StringComparison.OrdinalIgnoreCase)) return "Goblet";
        if (address.Contains("Shirogane", StringComparison.OrdinalIgnoreCase)) return "Shirogane";
        if (address.Contains("Empyreum", StringComparison.OrdinalIgnoreCase)) return "Empyreum";
        return string.Empty;
    }

    private static int MatchDesiredRow(List<CachedFriendEstate> liveRows, int desiredIndex, string desiredType, string desiredAddr)
    {
        if (!string.IsNullOrWhiteSpace(desiredAddr))
        {
            for (int i = 0; i < liveRows.Count; i++)
            {
                if (string.Equals(liveRows[i].Address, desiredAddr, StringComparison.OrdinalIgnoreCase))
                    return liveRows[i].RowIndex;
            }
        }

        if (!string.IsNullOrWhiteSpace(desiredType))
        {
            for (int i = 0; i < liveRows.Count; i++)
            {
                if (string.Equals(liveRows[i].EstateType, desiredType, StringComparison.OrdinalIgnoreCase))
                    return liveRows[i].RowIndex;
            }
        }

        if (desiredIndex >= 0 && desiredIndex < liveRows.Count)
            return liveRows[desiredIndex].RowIndex;

        return liveRows.Count == 1 ? liveRows[0].RowIndex : -1;
    }

    private unsafe void RestoreAddonAlphaIfVisibleUnsafe(bool closeIfScanOnly)
    {
        try
        {
            var addon = _gameGui.GetAddonByName<AtkUnitBase>(AddonName, 1);
            if (addon != null && addon->IsVisible)
            {
                if (addon->RootNode != null)
                    addon->RootNode->SetAlpha(255);
                if (closeIfScanOnly)
                    addon->Close(true);
            }
        }
        catch { }
    }

    public void Dispose()
    {
        _disposed = true;
        _scanQueue.Clear();
        _mode = PendingMode.None;
        _activeFriend = null;
        RestoreAddonAlphaIfVisibleUnsafe(closeIfScanOnly: false);
        _framework.Update -= OnFrameworkUpdate;
    }
}
