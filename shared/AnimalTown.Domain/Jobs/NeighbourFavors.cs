namespace AnimalTown.Jobs;

// The hosted job protocol still uses the original V1 selection and reward tables.
public static class ResidentJobRules
{
    internal const int LastTemplate=(int)JobTemplate.FavorLostItem;
    internal const int FavorCount=LastTemplate-(int)JobTemplate.FavorFruit+1;

    public static JobDefinition Definition(JobTemplate template)
    {
        if(template==JobTemplate.FavorVisit||template==JobTemplate.FavorMedicine)return new JobDefinition(template,JobFamily.Favor,1);
        if(template==JobTemplate.FavorLostItem)return new JobDefinition(template,JobFamily.Favor,2);
        return JobRulesV1.Definition(template);
    }

    internal static JobTemplate RewardTable(JobTemplate template)
    {
        if(template==JobTemplate.FavorVisit)return JobTemplate.FavorBall;
        if(template==JobTemplate.FavorMedicine)return JobTemplate.FavorFlowers;
        if(template==JobTemplate.FavorLostItem)return JobTemplate.DeliveryProperty;
        return template;
    }
}

public sealed partial class VillagerJobService
{
    private bool CanOfferNeighbourFavor(JobTemplate template,int npc)
    {
        if(template==JobTemplate.FavorLostItem)return state.Town.Koban.Enabled;
        return BuildingWorld.Available(state,BuildingWorld.Space(npc+1));
    }

    internal bool WantsHome(int npc,out bool due)
    {
        due=false;
        if(!Enabled||(uint)npc>=TownJobState.ResidentCount)return false;
        ref var job=ref ledger.Jobs[OfflineJobLedger.SharedStart+npc];
        due=job.Template==JobTemplate.FavorVisit?Now>=job.StageAt:job.Status==JobStatus.ReadyToReport;
        return (job.Status==JobStatus.Active||job.Status==JobStatus.ReadyToReport)&&
            (job.Template==JobTemplate.FavorVisit||job.Template==JobTemplate.FavorMedicine);
    }

    private int ActiveFavor(JobTemplate template)
    {
        if(!Enabled||!ledger.Player(state.ActiveProfile).IsValid)return -1;
        Reconcile(Now);
        for(int i=OfflineJobLedger.SharedStart;i<ledger.Jobs.Length;i++){
            ref var job=ref ledger.Jobs[i];
            if(job.Template==template&&job.Status==JobStatus.Active)return i;
        }
        return -1;
    }

    // A dose or recovered belonging travels with the errand, so it can never
    // be sold, dropped, or mistaken for a player's ordinary inventory item.
    private void MarkForReturn(int at,VillagerJobRecord job,JobIdentity evidence)
    {
        job.Claimant=ledger.Player(state.ActiveProfile);
        job.Evidence=evidence;
        job.EvidenceAt=Now;
        job.StageAt=Math.Max(Now,job.AcceptedAt);
        job.Target=default;
        job.Status=JobStatus.ReadyToReport;
        job.Revision++;
        ledger.Jobs[at]=job;
    }

    public bool TryCollectMedicine(out JobIdentity patient)
    {
        patient=default;
        if(!AtCounter)return false;
        int at=ActiveFavor(JobTemplate.FavorMedicine);
        if(at<0)return false;
        var job=ledger.Jobs[at];
        patient=job.Requester;
        MarkForReturn(at,job,job.Id);
        ledger.Revision++;
        return true;
    }

    public bool TryAskOfficer(KobanDuty officer,out VillagerJobRecord report)
    {
        report=default;
        if(!officer.InReach(state))return false;
        int at=ActiveFavor(JobTemplate.FavorLostItem);
        if(at<0)return false;
        report=ledger.Jobs[at];
        report.Status=JobStatus.Seeking;
        report.StageAt=Math.Max(Now,report.AcceptedAt);
        report.Revision++;
        ledger.Jobs[at]=report;
        ledger.Revision++;
        return true;
    }
}
