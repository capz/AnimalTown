using System;
using System.IO;
using System.Threading.Tasks;
using AnimalTown;
using Dolphin.Diagnostics;
using Dolphin.Graphics;

internal sealed partial class TownGame
{
    private readonly Transform shopkeeperPose=new Transform();
    private ModelInstance? shopkeeperActor;
    private Task<Model>? shopkeeperLoad;
    private int[]? shopkeeperPlans;
    private int shopkeeperTicket,shopkeeperLoading,shopkeeperLod=-1,shopkeeperWanted=-1;
    private long shopkeeperRetry;
    private bool shopkeeperWalking;

    private bool ShopkeeperPresent=>room==TownShop.Room&&shopkeeperActor!=null;
    private bool ShopkeeperInReach=>ShopkeeperPresent&&state.Shopkeeper.InReach(state);

    partial void StepShopkeeper()
    {
        if(room!=TownShop.Room)return;
        indoorCamera.TickShopConversation(screen!="world");
        state.Shopkeeper.Tick(state,screen!="world");
        if(shopkeeperActor==null)return;
        if(shopkeeperWalking!=state.Shopkeeper.Walking){
            shopkeeperWalking=state.Shopkeeper.Walking;
            shopkeeperActor.Animator.Play(shopkeeperWalking?ShopkeeperDuty.Walk:ShopkeeperDuty.Idle,true);
        }
        shopkeeperActor.Update(1f/30);
    }

    // Only the shop needs this actor. A pending whole-package swap never
    // removes the current duck or changes its position and interaction.
    private void PrepareShopkeeper(long now)
    {
        if(room!=TownShop.Room){
            if(shopkeeperLoad!=null&&!shopkeeperLoad.IsCompleted)return;
            if(shopkeeperLod>=0||shopkeeperLoad!=null)ReleaseShopkeeper();
            return;
        }
        var duty=state.Shopkeeper;
        shopkeeperWanted=villagers.Doors.PlayerExiting?VillagerAuthoredModels.ShopkeeperLevels-1:
            ShopkeeperDuty.SelectLod(state.X-duty.X,state.Z-ShopkeeperDuty.Back,shopkeeperWanted);
        var memory=visualMemory.Pressure;
        if(shopkeeperLoad==null&&(shopkeeperLod==shopkeeperWanted||now<shopkeeperRetry))return;
        Model? model=null;
        ModelInstance? instance=null;
        try{
            if(shopkeeperLoad==null){
                shopkeeperPlans??=VillagerVisualSwap.ShopkeeperCatalog();
                int lod=shopkeeperWanted;
                // When space is tight, prefer a smaller initial model over a
                // missing merchant. Upgrades can wait for headroom.
                while(!memory.TryReserve(shopkeeperPlans[lod*2+1],now,shopkeeperActor==null&&lod==VillagerAuthoredModels.ShopkeeperLevels-1,out shopkeeperTicket)){
                    if(shopkeeperActor!=null||++lod>=VillagerAuthoredModels.ShopkeeperLevels)return;
                }
                shopkeeperLoading=lod;
                shopkeeperLoad=ModelResources.LoadLodAsync(VillagerAuthoredModels.Shopkeeper,lod);
                return;
            }
            if(!shopkeeperLoad.IsCompleted)return;
            var completed=shopkeeperLoad;shopkeeperLoad=null;
            model=completed.GetAwaiter().GetResult();
            if(model.PackageBytes!=shopkeeperPlans![shopkeeperLoading*2])throw new InvalidDataException("Shopkeeper package differs from memory plan");
            if(shopkeeperActor!=null&&shopkeeperLoading!=shopkeeperWanted){
                memory.Cancel(shopkeeperTicket);shopkeeperTicket=0;
                return;
            }
            instance=model.CreateInstance(ModelMemoryPlan.MaximumInstanceBytes);
            VillagerEyes.BindService(VillagerAuthoredModels.ShopkeeperProfile,instance);
            shopkeeperWalking=duty.Walking;
            instance.Animator.Play(shopkeeperWalking?ShopkeeperDuty.Walk:ShopkeeperDuty.Idle,true);
            shopkeeperPose.Parent=worldRoot;
            const float size=VillagerCollision.ModelScale;
            shopkeeperPose.LocalScale=new Vector3(size,size,size);
            memory.Complete(shopkeeperTicket);shopkeeperTicket=0;
            DisposeShopkeeperActor();
            shopkeeperActor=instance;shopkeeperLod=shopkeeperLoading;
            instance=null;model=null;
            DebugOverlay.WriteLine("ANIMALTOWN SHOPKEEPER LOD "+shopkeeperLod);
        }catch(Exception error){
            memory.Cancel(shopkeeperTicket);shopkeeperTicket=0;
            shopkeeperRetry=now+VisualMemoryPressure.FailureBackoffUs;
            DebugOverlay.WriteLine("ANIMALTOWN SHOPKEEPER LOAD ERROR "+error.Message);
        }finally{instance?.Dispose();model?.Dispose();}
    }

    private void DisposeShopkeeperActor()
    {
        if(shopkeeperActor==null)return;
        var model=shopkeeperActor.Model;
        shopkeeperActor.Dispose();shopkeeperActor=null;model.Dispose();
        shopkeeperLod=-1;
    }

    private void ReleaseShopkeeper()
    {
        if(shopkeeperLoad!=null){
            try{shopkeeperLoad.GetAwaiter().GetResult().Dispose();}catch(Exception){}
            shopkeeperLoad=null;
        }
        visualMemory.Pressure.Cancel(shopkeeperTicket);shopkeeperTicket=0;
        DisposeShopkeeperActor();
        shopkeeperWanted=-1;shopkeeperRetry=0;
        state.Shopkeeper.Tick(state,false);
    }

    private void DrawShopkeeper()
    {
        if(!ShopkeeperPresent)return;
        var duty=state.Shopkeeper;
        if(!Visible(duty.X,ShopkeeperDuty.Back,VillagerCollision.ModelScale))return;
        shopkeeperPose.LocalPosition=SurfacePoint(duty.X,ShopkeeperDuty.Back);
        shopkeeperPose.LocalRotation=SurfaceRotation(ShopkeeperDuty.Back,duty.Yaw);
        renderer.DrawModel(shopkeeperActor!,shopkeeperPose);
        DrawEyes(OfficerEyeSlot,shopkeeperPose,shopkeeperActor!,VillagerEyes.ServiceFit);
    }
}
