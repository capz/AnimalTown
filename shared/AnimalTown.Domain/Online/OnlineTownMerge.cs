using AnimalTown.Jobs;

namespace AnimalTown.Online;

// Three-way reconciliation starts with the actual uploaded offline card. The
// caller owns a disposable candidate and publishes only after every check has
// succeeded. The baseline is the last card read back and acknowledged, never a
// newer backend snapshot that the console has not saved.
public static class OnlineTownMerge
{
    public static void Apply(GameState local,GameState baseline,GameState hosted,long now,OnlineResidentDecisions? residents=null)
    {
        ulong town=baseline.Town.Jobs.TownId;
        if(town==0||local.Town.Jobs.TownId!=town||hosted.Town.Jobs.TownId!=town||
            local.Visiting||baseline.Visiting||hosted.Visiting||local.IsOnlineProjection||baseline.IsOnlineProjection||hosted.IsOnlineProjection)
            throw new InvalidOperationException("These cards do not share one home lineage.");
        if(hosted.Town.CalendarZone!=0)
        {
            if(local.Town.CalendarZone!=0&&hosted.Town.CalendarZone!=local.Town.CalendarZone)
                throw new InvalidOperationException("The town calendar changed outside this card lineage.");
            local.Town.CalendarZone=hosted.Town.CalendarZone;
        }
        // Never lose a hosted announcement or prize while accepting a newer
        // offline checkpoint. A replaced resident does not inherit old claims.
        for(int i=0;i<local.Town.EventReceipts.Length;i++)
        {
            if(i>=TownEventCalendar.EventCount)
            {
                int p=i/TownEventCalendar.EventCount-1;
                if(!local.Profiles[p].Created||local.Town.Jobs.Player(p)!=hosted.Town.Jobs.Player(p))continue;
            }
            local.Town.EventReceipts[i]=Math.Max(local.Town.EventReceipts[i],hosted.Town.EventReceipts[i]);
        }
        local.CaptureProfile();baseline.CaptureProfile();hosted.CaptureProfile();
        local.Town.Jobs.MergeHostedVisitCooldowns(hosted.Town.Jobs);
        if(residents!=null)residents.Validate(local,baseline,hosted);
        else if(OnlineResidentDecisions.Changes(local,baseline)!=0||OnlineResidentDecisions.Changes(hosted,baseline)!=0)
            throw new InvalidOperationException("Review the offline resident changes before synchronizing.");
        bool automatic=residents?.IsAutomatic==true;
        var earned=new long[GameState.ProfileCount];
        for(int p=0;p<GameState.ProfileCount;p++)
        {
            if(automatic&&OnlineResidentDecisions.RemovedProfile(local,baseline,p))continue;
            var before=baseline.Profiles[p];var remote=hosted.Profiles[p];
            // Without an active card reservation, only passive consignment
            // earnings can change private currency. Never replay a remote
            // pocket debit over independently edited offline pockets.
            if(remote.Wallet!=before.Wallet||remote.Savings<before.Savings||remote.Tool!=before.Tool||remote.Shirt!=before.Shirt||!Equal(remote.Pockets,before.Pockets))
                throw new InvalidOperationException("Finish the pending online return before synchronizing.");
            earned[p]=remote.Savings-before.Savings;
        }

        bool localShop=ShopChanged(local,baseline),remoteShop=ShopChanged(hosted,baseline);
        if(residents!=null)MergeReviewedShop(local,baseline,hosted,residents);
        else if(localShop&&remoteShop&&!SameShop(local,hosted))
            throw new InvalidOperationException("The shared shop changed. Keep the card for reconciliation.");
        else if(remoteShop||!localShop)
        {
            local.Town.Shop.Decode(hosted.Town.Shop.Encode());
            Array.Copy(hosted.Town.Stock,local.Town.Stock,hosted.Town.Stock.Length);
            local.Town.StockCount=hosted.Town.StockCount;local.Town.Spending=hosted.Town.Spending;
        }
        for(int p=0;p<GameState.ProfileCount;p++)
        {
            int target=p;
            if(residents!=null)
            {
                var owner=baseline.Town.Jobs.Player(p);if(owner.IsEmpty)continue;
                var resolved=residents.Resolve(local,baseline,owner);if(resolved.IsEmpty)continue;
                target=local.Town.Jobs.FindPlayer(resolved);
                long proceeds=hosted.Town.Shop.Proceeds[p]-baseline.Town.Shop.Proceeds[p];
                if(proceeds<0)
                {
                    if(earned[p]<-proceeds)throw new InvalidOperationException("The hosted proceeds changed outside this card lineage.");
                    earned[p]+=proceeds;
                }
                else Credit(local,target,proceeds);
            }
            Credit(local,target,earned[p]);
        }

        // Existing town possessions are protected by the hosted command
        // boundary. A committed Keep can add a placement; its decision stands
        // and any overlapping offline possession is retained in the koban.
        if(automatic)ReconcileDeletedPlacements(local,baseline,hosted);
        for(int i=0;i<baseline.Town.PlacedCount;i++)
            if(Find(hosted,baseline.Town.Placed[i])<0)
            {
                if(automatic&&OnlineResidentDecisions.RemovedProfile(local,baseline,GameState.OwnerProfile(baseline.Town.Placed[i].Owner)))continue;
                throw new InvalidOperationException("A shared possession changed outside this card lineage.");
            }
        for(int i=0;i<hosted.Town.PlacedCount;i++)
        {
            var placed=hosted.Town.Placed[i];
            if(Find(baseline,placed)>=0)continue;
            bool lostOwner=automatic&&OnlineResidentDecisions.RemovedProfile(local,baseline,GameState.OwnerProfile(placed.Owner));
            if(!lostOwner&&Find(local,placed)>=0)continue;
            if(lostOwner||automatic&&NewResidentWinsPlacement(local,baseline,placed))
                HoldPlacement(local,placed);
            else KeepPlacement(local,placed);
        }
        local.Town.LostAndFound.MergeHostedAdditions(baseline.Town,hosted.Town);
        local.RestoreProfile(local.ActiveProfile);
        // A linked offline card advances personal time with commerce locked.
        // Match the adopted public shop to the day already applied on either
        // side. Never refill a display sold on that very day, or let a future
        // card force an early restock on the hosted clock.
        if(residents!=null||remoteShop||!localShop)
        {
            int today=CalendarMath.Day(now);
            if(local.Town.Day>hosted.Town.Day&&local.Town.Day<=today)
                local.RefreshHostedStock(local.Town.Day);
            else if(hosted.Town.Day>local.Town.Day&&hosted.Town.Day<=today)
            {
                int month=Math.Max(local.Town.Month,CalendarMath.Month(hosted.Town.Day));
                local.AdvanceHostedPersonalCalendar(hosted.Town.Day,month,local.Town.Month);
                local.Town.Day=hosted.Town.Day;
                local.Town.Month=month;
            }
        }
        local.ResidentJobs.MergeHostedReceipts(baseline,hosted,now,residents);
        local.Town.NotifyObjectsChanged();
    }

    static void Credit(GameState state,int profile,long amount)
    {
        if(amount==0)return;
        var personal=state.Profiles[profile];if(!personal.Created)throw new InvalidOperationException("Choose a resident for these proceeds.");
        long credit=Math.Min(amount,long.MaxValue-personal.Savings);personal.Savings+=credit;amount-=credit;
        if(state.Town.Shop.Proceeds[profile]>long.MaxValue-amount)throw new InvalidOperationException("The sale proceeds ledger is full.");
        state.Town.Shop.Proceeds[profile]+=amount;
    }

    static void MergeReviewedShop(GameState local,GameState baseline,GameState hosted,OnlineResidentDecisions residents)
    {
        var a=local.Town.Shop;var b=baseline.Town.Shop;var h=hosted.Town.Shop;
        if(!Equal(local.Town.Stock,baseline.Town.Stock)&&!Equal(local.Town.Stock,hosted.Town.Stock))
            throw new InvalidOperationException("Review the changed shop stock before synchronizing.");
        Array.Copy(hosted.Town.Stock,local.Town.Stock,hosted.Town.Stock.Length);
        local.Town.StockCount=hosted.Town.StockCount;local.Town.Spending=hosted.Town.Spending;
        for(int i=0;i<TownShop.StoredSaleCount;i++)
        {
            bool unchanged=a.SaleItems[i]==b.SaleItems[i]&&a.SalePrices[i]==b.SalePrices[i]&&a.SaleOwners[i]==b.SaleOwners[i];
            bool removedOwner=b.SaleItems[i]!=0&&OnlineResidentDecisions.RemovedProfile(local,baseline,b.SaleOwners[i]);
            if(removedOwner&&a.SaleItems[i]==0)continue; // Offline deletion already discarded the old unsold possession.
            if(residents.IsAutomatic&&h.SaleItems[i]!=0&&OnlineResidentDecisions.RemovedProfile(local,baseline,h.SaleOwners[i]))
            {
                if(unchanged){a.SaleItems[i]=0;a.SalePrices[i]=0;a.SaleOwners[i]=0;}
                continue;
            }
            if(!unchanged&&(a.SaleItems[i]!=h.SaleItems[i]||a.SalePrices[i]!=h.SalePrices[i]||a.SaleOwners[i]!=h.SaleOwners[i]))
                throw new InvalidOperationException("Review the changed listing before synchronizing.");
            a.SaleItems[i]=h.SaleItems[i];a.SalePrices[i]=h.SalePrices[i];
            a.SaleOwners[i]=h.SaleItems[i]==0?0:local.Town.Jobs.FindPlayer(residents.Resolve(local,baseline,baseline.Town.Jobs.Player(h.SaleOwners[i])));
        }
        for(int n=0;n<Town.SavedVillagerCount;n++)
        {
            int old=baseline.Town.Jobs.FindNpc(local.Town.Jobs.Npc(n));if(old<0)continue;
            a.NpcWallet[n]=h.NpcWallet[old];a.NpcCount[n]=h.NpcCount[old];a.NpcDay[n]=h.NpcDay[old];a.NpcTarget[n]=h.NpcTarget[old];
            Array.Copy(h.NpcItems,old*TownShop.NpcCapacity,a.NpcItems,n*TownShop.NpcCapacity,TownShop.NpcCapacity);
        }
        a.Revision=Math.Max(a.Revision,h.Revision);a.Revision=a.Revision==int.MaxValue?0:a.Revision+1;
    }

    // No static mutable merge state: concurrent hosts reconcile independently.
    static bool Equal(int[] a,int[] b)
    {if(a.Length!=b.Length)return false;for(int i=0;i<a.Length;i++)if(a[i]!=b[i])return false;return true;}
    static bool SameShop(GameState a,GameState b)=>a.Town.StockCount==b.Town.StockCount&&a.Town.Spending==b.Town.Spending&&Equal(a.Town.Stock,b.Town.Stock)&&Equal(a.Town.Shop.Encode(),b.Town.Shop.Encode());
    static bool ShopChanged(GameState a,GameState b)=>!SameShop(a,b);
    static bool Same(Placement a,Placement b)=>a.Item==b.Item&&a.X2==b.X2&&a.Z2==b.Z2&&a.Rotation==b.Rotation&&a.Room==b.Room&&a.Owner==b.Owner;
    static int Find(GameState state,Placement p)
    {for(int i=0;i<state.Town.PlacedCount;i++)if(Same(state.Town.Placed[i],p))return i;return -1;}

    static (int[] Matches,bool[] Used) MatchDeletedPlacements(GameState local,GameState baseline)
    {
        // Deleting a linked profile stages its decorations as unclaimable custody.
        // Match settled items first, then match items moved since the last checkpoint
        // as a multiset. The save has no per-placement IDs for offline furniture.
        var matches=new int[baseline.Town.PlacedCount];
        var used=new bool[local.Town.GroundCount];
        for(int i=0;i<matches.Length;i++)matches[i]=-1;
        for(int pass=0;pass<2;pass++)
            for(int i=0;i<matches.Length;i++)
            {
                var placed=baseline.Town.Placed[i];int owner=GameState.OwnerProfile(placed.Owner);
                if(matches[i]>=0||!OnlineResidentDecisions.RemovedProfile(local,baseline,owner))continue;
                for(int ground=0;ground<used.Length;ground++)
                {
                    var receipt=local.Town.LostAndFound.RecoveryAt(ground);
                    if(used[ground]||receipt?.Source!=TownRecoverySource.ProfileDeletion||receipt.CustodyOwner!=owner||receipt.Item!=placed.Item)continue;
                    if(pass==0&&(receipt.X!=placed.X||receipt.Z!=placed.Z||receipt.Room!=placed.Room||receipt.Rotation!=placed.Rotation))continue;
                    used[ground]=true;matches[i]=ground;break;
                }
            }
        return (matches,used);
    }

    // Capacity recovery may expose genuinely new objects, whose destination is
    // already Koban. Matching settled items stay hidden for reconciliation.
    public static void ExposeNewDeletedCustody(GameState local,GameState baseline)
    {
        if(!local.Town.LostAndFound.HasPendingDeletedPlacements)return;
        var (_,used)=MatchDeletedPlacements(local,baseline);
        for(int i=0;i<used.Length;i++)
            if(!used[i]&&local.Town.LostAndFound.RecoveryAt(i)?.Source==TownRecoverySource.ProfileDeletion)
                local.Town.LostAndFound.ClearRecovery(i);
    }

    static void ReconcileDeletedPlacements(GameState local,GameState baseline,GameState hosted)
    {
        var (matches,used)=MatchDeletedPlacements(local,baseline);
        var consumed=new bool[used.Length];
        for(int i=0;i<matches.Length;i++)
        {
            var placed=baseline.Town.Placed[i];
            if(!OnlineResidentDecisions.RemovedProfile(local,baseline,GameState.OwnerProfile(placed.Owner)))continue;
            int held=matches[i];
            if(Find(hosted,placed)<0){if(held>=0)consumed[held]=true;continue;}
            if(placed.Room==0&&local.Town.PlacedCount<local.Town.Placed.Length&&!GroundOverlaps(local,placed)&&
                local.ValidPlacement(placed,GameState.SharedPlacementOwner))
            {
                var shared=local.Town.Placed[local.Town.PlacedCount++];
                shared.Copy(placed);shared.Owner=GameState.SharedPlacementOwner;
                if(held>=0)consumed[held]=true;
            }
            else if(held<0)HoldPlacement(local,placed);
        }
        for(int i=consumed.Length-1;i>=0;i--)
        {
            if(consumed[i])local.Town.RemoveGround(i);
            else if(local.Town.LostAndFound.RecoveryAt(i)?.Source==TownRecoverySource.ProfileDeletion)
                local.Town.LostAndFound.ClearRecovery(i);
        }
    }

    static bool GroundOverlaps(GameState local,Placement placement)
    {
        for(int i=0;i<local.Town.GroundCount;i++)
        {
            var item=local.Town.Ground[i];
            if(item.Kind!=4&&Furniture.Covers(placement,item.X,item.Z))return true;
        }
        return false;
    }

    public static bool NewResidentWinsPlacement(GameState local,GameState baseline,Placement placement)
    {
        for(int i=0;i<local.Town.PlacedCount;i++)
        {
            var item=local.Town.Placed[i];
            if(OnlineResidentDecisions.IsNewProfile(local,baseline,GameState.OwnerProfile(item.Owner))&&Overlaps(item,placement))return true;
        }
        if(placement.Room!=0)return false;
        int width=placement.CellsWide,depth=placement.CellsDeep;
        for(int z=placement.Z;z<placement.Z+depth;z++)for(int x=placement.X;x<placement.X+width;x++)
            if(NewResidentWinsGround(local,baseline,x,z))return true;
        return false;
    }

    public static bool NewResidentWinsGround(GameState local,GameState baseline,int x,int z)
    {
        for(int p=0;p<GameState.ProfileCount;p++)
            if(OnlineResidentDecisions.IsNewProfile(local,baseline,p)&&local.GardenContains(p,x,z))return true;
        int ground=local.Town.FindGround(x,z);
        if(ground>=0&&!local.Town.Ground[ground].IsGenerated&&OnlineResidentDecisions.IsNewProfile(local,baseline,local.Town.Ground[ground].Owner))
        {
            int previous=baseline.Town.FindGround(x,z);
            if(previous<0)return true;
            var current=local.Town.Ground[ground];var before=baseline.Town.Ground[previous];
            if(current.Item!=before.Item||current.PackedKind!=before.PackedKind||current.Day!=before.Day||current.Owner!=before.Owner)return true;
        }
        for(int i=0;i<local.Town.PlacedCount;i++)
        {
            var item=local.Town.Placed[i];
            if(item.Room!=0||!OnlineResidentDecisions.IsNewProfile(local,baseline,GameState.OwnerProfile(item.Owner)))continue;
            if(Furniture.Covers(item,x,z))return true;
        }
        return false;
    }

    public static void HoldPlacement(GameState local,Placement placement)
    {
        int owner=GameState.OwnerProfile(placement.Owner);
        if((uint)owner>=GameState.ProfileCount||!local.Profiles[owner].Created)owner=local.Town.ResidentOwner;
        if(!local.Town.LostAndFound.Add(placement.Item,placement.X,placement.Z,owner,local.Town.Day,false,out _))
            throw new InvalidOperationException("Make room in Koban before synchronizing.");
    }
    public static bool Overlaps(Placement a,Placement b)
    {
        if(a.Room!=b.Room)return false;
        BuildingWorld.Footprint(a,out int aw,out int ah);BuildingWorld.Footprint(b,out int bw,out int bh);
        return a.Left<b.Left+bw&&b.Left<a.Left+aw&&a.Back<b.Back+bh&&b.Back<a.Back+ah;
    }
    public static void KeepPlacement(GameState local,Placement placed)
    {
        var actor=TownItemActor.LocalResident(local);
        for(int j=local.Town.PlacedCount-1;j>=0;j--)
            if(Overlaps(placed,local.Town.Placed[j])&&!TownItemActions.RemovePlacement(local,local,actor,j))
                throw new InvalidOperationException("Make room in the koban before resolving this spot.");
        if(placed.Room==0)
        {
            for(int i=local.Town.GroundCount-1;i>=0;i--)
            {
                var ground=local.Town.Ground[i];
                if(ground.Kind!=4&&Furniture.Covers(placed,ground.X,ground.Z)&&
                    !TownItemActions.RemoveGround(local,local,actor,i))
                    throw new InvalidOperationException("That spot cannot be cleared safely.");
            }
        }
        if(local.Town.PlacedCount==local.Town.Placed.Length||!local.ValidPlacement(placed))
            throw new InvalidOperationException("This placement does not fit. Keep the other placement or finish later.");
        local.Town.Placed[local.Town.PlacedCount++].Copy(placed);
    }
}
