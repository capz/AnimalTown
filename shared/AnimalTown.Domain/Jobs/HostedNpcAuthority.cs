namespace AnimalTown.Jobs;

public sealed partial class OfflineJobLedger
{
    public string HostedNpcAuthorityId { get; private set; } = "";

    // The caller must commit and verify this marker on the selected card
    // before submitting the corresponding checkpoint for server activation.
    public bool StageHostedNpcAuthority(string id)
    {
        if (!Initialized || !OnlineCardCredential.Identifier(id)) return false;
        if (HostedNpcAuthorityId == id) return true;
        if (HostedNpcAuthorityId.Length != 0 || OutboundVisit != null || NpcMove.Pending) return false;
        HostedNpcAuthorityId = id;
        return true;
    }

    // Clear only in response to a terminal receipt for this exact authority.
    public bool ClearHostedNpcAuthority(string id)
    {
        if (id.Length == 0 || HostedNpcAuthorityId != id) return false;
        HostedNpcAuthorityId = "";
        return true;
    }

    private void WriteNpcHostedAuthority(JobWireWriter w) => w.Text(HostedNpcAuthorityId);

    private void ReadNpcHostedAuthority(JobWireReader r, int version)
    {
        HostedNpcAuthorityId = version >= 15 ? r.Text(36) : "";
        if (HostedNpcAuthorityId.Length != 0 &&
            (!OnlineCardCredential.Identifier(HostedNpcAuthorityId) || OutboundVisit != null || NpcMove.Pending))
            throw new InvalidOperationException("Invalid hosted NPC authority");
    }
}
