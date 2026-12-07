using System;
using AnimalTown.Online;

// Only the current People menu's bounded values survive renderer recreation.
// Authoritative mute membership and the reliable transport remain visit-owned
// separately; this context neither predicts mute success nor sends commands.
internal sealed class OnlineModerationContext
{
    readonly OnlineId self;
    internal readonly OnlineId[] People = new OnlineId[3];
    internal readonly string[] Names = new string[3];
    internal readonly OnlineChatMessage[] Messages = new OnlineChatMessage[3];
    internal int PeopleCount { get; private set; }
    internal int MessageCount { get; private set; }
    internal OnlineId Person { get; private set; }
    internal string PersonName { get; private set; } = "";
    internal OnlineChatMessage Message { get; private set; }
    internal int Mode { get; private set; }
    internal int Selected { get; private set; }
    internal string PanelStatus { get; private set; } = "";
    internal bool SettingsMuted;
    internal bool Active => Mode >= 12;
    internal OnlineCommand? Operation { get; private set; }
    internal bool Waiting { get; private set; }
    internal bool HasResult { get; private set; }
    internal OnlineCommandKind ResultKind { get; private set; }
    internal int ResultStatus { get; private set; }
    internal string ResultError { get; private set; } = "";
    internal bool CanChangeSelection => Operation == null && !Waiting && !HasResult;
    OnlineId sentId, entity;
    OnlineCommandKind kind;
    long cursor;
    int mute;

    internal OnlineModerationContext(OnlineId self) { this.self = self; }

    internal bool CopyPeople(OnlineVisitState state)
    {
        if (!CanChangeSelection) return false;
        PeopleCount = 0;
        for (int i = 0; i < state.Humans.Length && PeopleCount < People.Length; i++)
        {
            var human = state.Humans[i]; if (!human.Present || human.Id.IsEmpty) continue;
            People[PeopleCount] = human.Id; Names[PeopleCount++] = human.Name;
        }
        for (int i = PeopleCount; i < People.Length; i++) { People[i] = default; Names[i] = ""; }
        return true;
    }
    internal bool SelectPerson(int index)
    {
        if (!CanChangeSelection || (uint)index >= PeopleCount || People[index].Same(self)) return false;
        Person = People[index]; PersonName = Names[index]; Message = default; return true;
    }
    internal bool CopyMessages(OnlineVisitState state)
    {
        if (!CanChangeSelection || Person.IsEmpty) return false;
        MessageCount = 0;
        for (int i = state.ChatCount - 1; i >= 0 && MessageCount < Messages.Length; i--)
        {
            var message = state.ChatAt(i); if (message.Sender.Same(Person)) Messages[MessageCount++] = message;
        }
        for (int i = MessageCount; i < Messages.Length; i++) Messages[i] = default;
        return true;
    }
    internal bool SelectMessage(int index)
    {
        if (!CanChangeSelection || (uint)index >= MessageCount || Messages[index].Cursor <= 0 || !Messages[index].Sender.Same(Person)) return false;
        Message = Messages[index]; return true;
    }
    internal void RememberPanel(int mode, int selected, string status)
    {
        if (mode < 12 || mode > 16 || selected < 0 || selected > 3) throw new ArgumentOutOfRangeException(nameof(mode));
        if (Waiting && mode != Mode) throw new InvalidOperationException("A pending moderation panel cannot change.");
        Mode = mode; Selected = selected; PanelStatus = status;
    }
    internal static int SettingsSelection(bool wasMuted, bool nowMuted, int selected)
    {
        // Existing actions: mute, unmute, report, back. A newly authoritative
        // mute can remove the mute row; choose Back rather than reverse it.
        int action = wasMuted ? selected + 1 : selected;
        return nowMuted ? action == 0 ? 2 : Math.Min(2, action - 1) : Math.Min(3, action);
    }
    internal bool Close()
    {
        if (!Abandon()) return false;
        Mode = 0; Selected = 0; PanelStatus = ""; return true;
    }
    internal OnlineCommand? Prepare(OnlineCommandKind action, OnlineId target, long revision = 0, int value = 0)
    {
        if (!Active || Waiting || HasResult || target.IsEmpty || target.Same(self) || !target.Same(Person)) return null;
        if (action == OnlineCommandKind.Mute ? revision != 0 || value < 0 || value > 1 :
            action != OnlineCommandKind.Report || value != 0 || Message.Cursor <= 0 || revision != Message.Cursor || !target.Same(Message.Sender)) return null;
        if (Operation != null) return kind == action && entity.Same(target) && cursor == revision && mute == value && ValidBody() ? Operation : null;
        kind = action; entity = target; cursor = revision; mute = value; sentId = default;
        Operation = new OnlineCommand { Kind = action, Entity = target, Revision = revision, A = value }; return Operation;
    }
    bool ValidBody() => Operation != null && Operation.Kind == kind && Operation.Entity.Same(entity) && Operation.Revision == cursor &&
        Operation.A == mute && Operation.B == 0 && Operation.C == 0 && Operation.D == 0 && Operation.E == 0 && Operation.F == 0 && Operation.Text == "" &&
        (sentId.IsEmpty || sentId.Same(Operation.Id));
    internal bool Sent()
    {
        if (Waiting || HasResult || !ValidBody() || Operation!.Id.IsEmpty || !sentId.IsEmpty && !sentId.Same(Operation.Id)) return false;
        sentId = Operation.Id; Waiting = true; return true;
    }
    internal bool ApplyReply(OnlineId id, OnlineCommandKind action, int status, string error)
    {
        if (!Waiting || !ValidBody() || sentId.IsEmpty || !sentId.Same(id) || !Operation!.Id.Same(id) || action != kind) return false;
        Waiting = false; ResultKind = action; ResultStatus = status; ResultError = error; HasResult = true;
        if (status >= 200 && status < 300) Operation = null;
        return true;
    }
    internal void ConsumeResult() { HasResult = false; }
    internal bool Abandon()
    {
        if (Waiting || HasResult) return false;
        Operation = null; sentId = default; return true;
    }
}
