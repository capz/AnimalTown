namespace AnimalTown.Online;

public enum OnlinePeoplePage { Closed, People, Person, Muted, Messages, Confirm, Reported }
public enum OnlineMuteKnowledge { Unknown, Unmuted, Muted }

// Visit-owned screen state. Selections are values copied from the recipient's
// accepted roster/history, never live actor slots or indices into the chat ring.
public sealed class OnlineModerationState
{
    readonly OnlineId self;
    readonly OnlineId[] people = new OnlineId[3], knownPeople = new OnlineId[32];
    readonly string[] names = new string[3];
    readonly OnlineMuteKnowledge[] knownMute = new OnlineMuteKnowledge[32];
    readonly OnlineChatMessage[] messages = new OnlineChatMessage[32];
    int knownCount, nextKnown;
    OnlineId sentId, operationPerson;
    OnlineCommandKind operationKind;
    long operationCursor;
    int operationMute;
    OnlinePeoplePage actionPage;

    public OnlineModerationState(OnlineId selfOnlineId)
    {
        if (selfOnlineId.IsEmpty) throw new ArgumentException("A person identity is required.");
        self = selfOnlineId;
    }

    public OnlinePeoplePage Page { get; private set; }
    public int Selected { get; private set; }
    public OnlineId PersonId { get; private set; }
    public string PersonName { get; private set; } = "";
    public bool SelfSelected => !PersonId.IsEmpty && PersonId.Same(self);
    public string Status { get; private set; } = "";
    public OnlineCommand? Operation { get; private set; }
    public bool Waiting { get; private set; }
    public int PeopleCount { get; private set; }
    public int MessageCount { get; private set; }
    public OnlineChatMessage SelectedMessage { get; private set; }
    public bool HasMessage => SelectedMessage.Cursor > 0 && !SelectedMessage.Sender.IsEmpty;

    public OnlineId PersonIdAt(int index)
    { if ((uint)index >= PeopleCount) throw new ArgumentOutOfRangeException(nameof(index)); return people[index]; }
    public string PersonNameAt(int index)
    { if ((uint)index >= PeopleCount) throw new ArgumentOutOfRangeException(nameof(index)); return names[index]; }
    public OnlineChatMessage MessageAt(int index)
    { if ((uint)index >= MessageCount) throw new ArgumentOutOfRangeException(nameof(index)); return messages[index]; }

    public bool MoveSelection(int direction, int rowCount)
    {
        if (Waiting || Operation != null || Page == OnlinePeoplePage.Closed || rowCount < 1 || rowCount > 33 ||
            direction != -1 && direction != 1) return false;
        Selected = (Selected + direction + rowCount) % rowCount; return true;
    }

    public bool OpenPeople(OnlineVisitState state)
    {
        if (Operation != null || Waiting) return false;
        ClearPerson(); PeopleCount = 0;
        for (int i = 0; i < state.Humans.Length && PeopleCount < people.Length; i++)
        {
            var human = state.Humans[i];
            if (!human.Present || human.Id.IsEmpty) continue;
            bool duplicate = false;
            for (int j = 0; j < PeopleCount; j++) if (people[j].Same(human.Id)) duplicate = true;
            if (duplicate) continue;
            people[PeopleCount] = human.Id; names[PeopleCount] = human.Name; PeopleCount++;
        }
        for (int i = PeopleCount; i < people.Length; i++) { people[i] = default; names[i] = ""; }
        Selected = 0; Status = ""; Page = OnlinePeoplePage.People; return true;
    }

    public bool SelectPerson(int index)
    {
        if (Operation != null || Waiting || Page != OnlinePeoplePage.People || (uint)index >= PeopleCount) return false;
        ClearPerson(); Selected = 0; PersonId = people[index]; PersonName = names[index];
        Page = ConfirmedMute(PersonId) == OnlineMuteKnowledge.Muted ? OnlinePeoplePage.Muted : OnlinePeoplePage.Person;
        Status = ""; return true;
    }

    public bool OpenMessages(OnlineVisitState state)
    {
        if (Operation != null || Waiting || PersonId.IsEmpty || SelfSelected ||
            Page != OnlinePeoplePage.Person && Page != OnlinePeoplePage.Muted) return false;
        ClearMessages();
        for (int i = 0; i < state.ChatCount && MessageCount < messages.Length; i++)
        {
            var message = state.ChatAt(i);
            if (message.Sender.Same(PersonId)) messages[MessageCount++] = message;
        }
        Selected = 0; Status = ""; Page = OnlinePeoplePage.Messages; return true;
    }

    public bool SelectMessage(int index)
    {
        if (Operation != null || Waiting || Page != OnlinePeoplePage.Messages || (uint)index >= MessageCount) return false;
        var message = messages[index];
        if (message.Cursor <= 0 || !message.Sender.Same(PersonId) || SelfSelected) return false;
        Selected = 0; SelectedMessage = message; Status = ""; Page = OnlinePeoplePage.Confirm; return true;
    }

    public OnlineCommand? PrepareMute(bool mute)
    {
        if (Waiting || SelfSelected || PersonId.IsEmpty) return null;
        if (Operation != null) return SameOperation(OnlineCommandKind.Mute, PersonId, 0, mute ? 1 : 0) ? Operation : null;
        if (Page != OnlinePeoplePage.Person && Page != OnlinePeoplePage.Muted && Page != OnlinePeoplePage.Reported) return null;
        actionPage = Page;
        return Prepare(OnlineCommandKind.Mute, PersonId, 0, mute ? 1 : 0);
    }

    public OnlineCommand? PrepareReport()
    {
        if (Waiting || SelfSelected || !HasMessage || Page != OnlinePeoplePage.Confirm) return null;
        if (Operation != null) return SameOperation(OnlineCommandKind.Report, SelectedMessage.Sender, SelectedMessage.Cursor, 0) ? Operation : null;
        actionPage = OnlinePeoplePage.Confirm;
        return Prepare(OnlineCommandKind.Report, SelectedMessage.Sender, SelectedMessage.Cursor, 0);
    }

    OnlineCommand Prepare(OnlineCommandKind kind, OnlineId person, long cursor, int mute)
    {
        operationKind = kind; operationPerson = person; operationCursor = cursor; operationMute = mute;
        sentId = default; Status = "";
        Operation = new OnlineCommand { Kind = kind, Entity = person, Revision = cursor, A = mute };
        return Operation;
    }

    bool SameOperation(OnlineCommandKind kind, OnlineId person, long cursor, int mute)
        => Operation != null && operationKind == kind && operationPerson.Same(person) &&
           operationCursor == cursor && operationMute == mute && ValidOperation();

    bool ValidOperation()
        => Operation != null && Operation.Kind == operationKind && Operation.Entity.Same(operationPerson) &&
           Operation.Revision == operationCursor && Operation.A == operationMute && Operation.B == 0 &&
           Operation.C == 0 && Operation.D == 0 && Operation.E == 0 && Operation.F == 0 && Operation.Text == "";

    // Call only after the reliable visit accepted this exact command and assigned
    // its ID. Reconnect and an explicit retry retain that operation and ID.
    public bool Sent()
    {
        if (Waiting || !ValidOperation() || Operation!.Id.IsEmpty || !sentId.IsEmpty && !sentId.Same(Operation.Id)) return false;
        sentId = Operation.Id; Waiting = true; Status = "Waiting for confirmation…"; return true;
    }

    public bool ApplyReply(OnlineId id, OnlineCommandKind kind, int status, string error)
    {
        if (!Waiting || !ValidOperation() || sentId.IsEmpty || !sentId.Same(id) || !Operation!.Id.Same(id) || kind != operationKind) return false;
        Waiting = false;
        if (status < 200 || status >= 300)
        {
            Page = actionPage; Status = "That action could not be confirmed. Try again, or go back."; return true;
        }
        if (operationKind == OnlineCommandKind.Mute)
        {
            RememberMute(operationPerson, operationMute != 0 ? OnlineMuteKnowledge.Muted : OnlineMuteKnowledge.Unmuted);
            Page = operationMute != 0 ? OnlinePeoplePage.Muted : OnlinePeoplePage.Person;
            Status = operationMute != 0 ? "Muted." : "Unmuted.";
        }
        else { Page = OnlinePeoplePage.Reported; Status = "Report received."; }
        Selected = 0; ClearOperation(); return true;
    }

    public OnlineMuteKnowledge ConfirmedMute(OnlineId id)
    {
        if (id.IsEmpty) return OnlineMuteKnowledge.Unknown;
        for (int i = 0; i < knownCount; i++) if (knownPeople[i].Same(id)) return knownMute[i];
        return OnlineMuteKnowledge.Unknown;
    }

    void RememberMute(OnlineId id, OnlineMuteKnowledge value)
    {
        for (int i = 0; i < knownCount; i++) if (knownPeople[i].Same(id)) { knownMute[i] = value; return; }
        int at;
        if (knownCount < knownPeople.Length) at = knownCount++;
        else { at = nextKnown; nextKnown = (nextKnown + 1) % knownPeople.Length; }
        knownPeople[at] = id; knownMute[at] = value;
    }

    public bool Back()
    {
        if (Waiting) return false;
        var page = Page;
        ClearOperation(); Status = "";
        if (page == OnlinePeoplePage.Closed) return false;
        if (page == OnlinePeoplePage.Confirm) { SelectedMessage = default; Page = OnlinePeoplePage.Messages; }
        else if (page == OnlinePeoplePage.Messages) { ClearMessages(); Page = ConfirmedMute(PersonId) == OnlineMuteKnowledge.Muted ? OnlinePeoplePage.Muted : OnlinePeoplePage.Person; }
        else if (page == OnlinePeoplePage.People) { ClearPerson(); Page = OnlinePeoplePage.Closed; }
        else { ClearPerson(); Page = OnlinePeoplePage.People; }
        Selected = 0; return true;
    }

    public bool Done()
    {
        if (Waiting) return false;
        ClearOperation(); ClearPerson(); Selected = 0; Status = ""; Page = OnlinePeoplePage.People; return true;
    }

    void ClearOperation() { Operation = null; sentId = default; }
    void ClearMessages() { Array.Clear(messages, 0, messages.Length); MessageCount = 0; SelectedMessage = default; }
    void ClearPerson() { PersonId = default; PersonName = ""; ClearMessages(); }
}
