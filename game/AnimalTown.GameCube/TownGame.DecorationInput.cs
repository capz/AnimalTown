using System;
using AnimalTown;
using Dolphin.Input;
using Dolphin.Timing;

internal sealed partial class TownGame
{
    private readonly Decoration decor=new Decoration();
    private readonly MenuNavigation decorNavigation=new MenuNavigation();
    private readonly int[] stockSlots=new int[GameState.MaximumPockets];
    private int stockCount,stockIndex;
    private bool leavingDecor,decorStock,turnPending,dragging;
    private long liftAt,noticeUntil;
    private string decorNotice="";

    private void OpenFurniture()
    {
        stockCount=0;
        for(int i=0;i<state.Capacity;i++)
            if(Decoration.InStock(state,i))stockSlots[stockCount++]=i;
        stockIndex=0;
        decorStock=true;
    }
    private void DecorationInput(ControllerState p)
    {
        long now=Clock.Timestamp;
        if(!Decoration.Available(state)||!decorStock&&!decor.Carrying&&p.DPadDown.WasPressed){
            decor.Cancel();turnPending=dragging=decorStock=false;noticeUntil=0;
            leavingDecor=p.DPadDown.IsHeld;
            indoorCamera.Decorate(false);
            screen="world";return;
        }
        if(decorStock){
            if(p.B.WasPressed||p.X.WasPressed){decorStock=false;return;}
            int d=decorNavigation.Read(screen,1,p.Stick.X,p.Stick.Y,(int)p.PressedButtons,now,true);
            if(stockCount==0)return;
            int delta=d==MenuNavigation.Left?-1:d==MenuNavigation.Right?1:d==MenuNavigation.Up?-5:d==MenuNavigation.Down?5:0;
            stockIndex=Math.Clamp(stockIndex+delta,0,stockCount-1);
            if(p.A.WasPressed&&decor.Choose(state,stockSlots[stockIndex]))decorStock=false;
            return;
        }
        if(p.DPadLeft.WasPressed||p.DPadRight.WasPressed)decor.ToggleGrid();
        if(room!=0&&p.DPadUp.WasPressed)Decoration.ToggleLight(state);
        float x=p.Stick.X,y=p.Stick.Y;
        if(room!=0){
            indoorCamera.Tick(p.CStick.X,p.L.WasPressed);
            indoorCamera.Movement(x,y,out x,out y);
        }
        int dir=decorNavigation.Read(screen,0,x,y,0,now,true);
        if(p.B.WasPressed){
            decorStock=decor.FromPocket;
            decor.Cancel();turnPending=dragging=false;noticeUntil=0;return;
        }
        if(!decor.Carrying&&!turnPending){
            if(p.X.WasPressed){noticeUntil=0;OpenFurniture();return;}
            if(p.Y.WasPressed){
                noticeUntil=0;
                if(decor.SelectTabletop(state))DecorNotice("Pack the top item first");
                else if(decor.Selection(state)>=0&&!decor.Pack(state))DecorNotice("Backpack full");
                return;
            }
            if(p.A.WasPressed&&decor.Selection(state)>=0){
                noticeUntil=0;turnPending=true;liftAt=now+200000;
            }
        }
        // A quick tap turns once. Moving the stick starts a drag immediately,
        // even before the long-press timer has elapsed.
        if(turnPending){
            if(!p.A.IsHeld){
                turnPending=false;
                if(decor.Lift(state)){
                    decor.Turn();
                    string? reason=decor.Block(state);
                    if(reason==null)decor.Commit(state);
                    else{DecorNotice(reason);decor.Cancel();}
                }
                return;
            }
            if(now>=liftAt||dir!=0){
                dragging=decor.Lift(state);turnPending=false;
            }
        }
        if(dir!=0){
            noticeUntil=0;
            decor.Move(dir==MenuNavigation.Left?-1:dir==MenuNavigation.Right?1:0,
                dir==MenuNavigation.Up?-1:dir==MenuNavigation.Down?1:0);
        }
        if(!decor.Carrying)return;
        if(p.R.WasPressed)decor.Turn();
        if(dragging?!p.A.IsHeld:p.A.WasPressed){
            // A blocked release leaves a movable draft, with the original safe.
            dragging=false;
            decor.Commit(state);
        }
    }
    private void DecorNotice(string text){decorNotice=text;noticeUntil=Clock.Timestamp+1600000;}
}
