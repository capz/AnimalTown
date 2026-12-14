#if ANIMALTOWN_ONLINE_PLAY
using System;
using AnimalTown;
using Dolphin.Diagnostics;

internal sealed partial class TownGame
{
    private int departureRoom = -1, departureWaypoint, departureBlocked;
    private bool departureExitStarted;

    private bool WalkToPostcardFlight(HelipadDeparture departure)
    {
        if (villagers.Doors.Busy(0)) return false;
        if (room != departureRoom)
        {
            departureRoom = room;
            departureWaypoint = departureBlocked = 0;
            if (room == 0) DebugOverlay.WriteLine("ANIMALTOWN POSTCARD EXITED HOUSE");
        }
        if (room != 0 && departureExitStarted)
        {
            TravelRestartRequested = true;
            return false;
        }

        var path = room == 0 ? departure.ToHelipad : departure.ToDoor;
        var goal = path[departureWaypoint];
        float dx = goal.X - state.X, dz = goal.Z - state.Z;
        float distance = (float)Math.Sqrt(dx * dx + dz * dz);
        if (distance > .01f)
        {
            float step = Math.Min(1, PlayerMovement.WalkStep / distance);
            float x = state.X + dx * step, z = state.Z + dz * step;
            if (!BuildingWorld.Segment(state, room, state.X, state.Z, x, z, 0, true))
            {
                if (++departureBlocked >= PortalSystem.MaximumWait) TravelRestartRequested = true;
                return false;
            }
            if (room == 0) state.Town.Traffic.Traverse(state.Town, state.X, state.Z, x, z);
            state.X = x;
            state.Z = z;
            facingYaw = PlayerMovement.Yaw(dx, dz);
            PlayerMovement.Target(dx, dz, out faceX, out faceZ);
            moveClip = 0;
            desiredPlayerSpeed = 1.05f;
            departureBlocked = 0;
            return true;
        }

        if (departureWaypoint < path.Length - 1) departureWaypoint++;
        else if (room == 0) StartHelipadFlight(goal.X, goal.Z, leaveView: true);
        else
        {
            departureExitStarted = villagers.Doors.Request(state, 0, BuildingWorld.Building(room));
            if (!departureExitStarted) TravelRestartRequested = true;
        }
        return false;
    }
}
#endif
