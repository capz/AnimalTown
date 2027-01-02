using AnimalTown;

internal sealed partial class TownGame
{
    internal int MusicSelection=>events.Music>=0?events.Music:day;

    // Input is dispatched before the world step. Refresh before accepting a
    // transaction at an event boundary or immediately after a long save.
    internal void CheckActionDate()
    {
        if(!resourcesReady||Saving||session.Draft!=null||state.IsOnlineProjection)return;
        ReadWeatherClock();
        if(townClock.TownDay>state.Town.Day)ReconcileDay();
    }
}
