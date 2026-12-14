namespace AnimalTown;

public sealed class HelipadDeparture
{
    public ActorLocation[] ToDoor { get; }
    public ActorLocation[] ToHelipad { get; }

    private HelipadDeparture(ActorLocation[] toDoor, ActorLocation[] toHelipad)
    {
        ToDoor = toDoor;
        ToHelipad = toHelipad;
    }

    public static HelipadDeparture? Plan(GameState town)
    {
        var start = BuildingWorld.Location(town, 0);
        int room = start.Space.Value;
        if (BuildingWorld.PersonalRoom(room) != 1 || BuildingWorld.RoomProfile(room) != town.ActiveProfile ||
            !HelipadSite.TryArrival(town, out float boardX, out float boardZ)) return null;

        BuildingWorld.InsideDoor(town, room, out float doorX, out float doorZ);
        var toDoor = Route(town, room, start.X, start.Z, doorX, doorZ);
        if (toDoor == null) return null;

        BuildingWorld.Entrance(town, BuildingWorld.Building(room), out float outsideX, out float outsideZ);
        var toHelipad = Route(town, 0, outsideX, outsideZ + 1, boardX, boardZ);
        return toHelipad == null ? null : new HelipadDeparture(toDoor, toHelipad);
    }

    private static ActorLocation[]? Route(GameState town, int space, float startX, float startZ, float endX, float endZ)
    {
        var destination = new ActorLocation(space, endX, endZ, 0);
        if (!BuildingWorld.CanStand(town, space, startX, startZ, 0)) return null;
        if (BuildingWorld.Segment(town, space, startX, startZ, endX, endZ, 0))
            return new[] { destination };

        int width = space == 0 ? Town.Width : BuildingWorld.Size(town, space) * 2;
        int height = space == 0 ? Town.Height : width;
        float step = space == 0 ? 1f : .5f;
        int start = (int)(startZ / step) * width + (int)(startX / step);
        var parents = new ushort[width * height];
        var queue = new ushort[parents.Length];
        int front = 0, back = 1;
        queue[0] = (ushort)start;
        parents[start] = (ushort)(start + 1);

        while (front < back)
        {
            int current = queue[front++], x = current % width, z = current / width;
            float rx = current == start ? startX : (x + .5f) * step;
            float rz = current == start ? startZ : (z + .5f) * step;
            if (Math.Abs(rx - endX) <= step && Math.Abs(rz - endZ) <= step &&
                BuildingWorld.Segment(town, space, rx, rz, endX, endZ, 0))
            {
                int length = 1;
                for (int cell = current; cell != start; cell = parents[cell] - 1) length++;
                var path = new ActorLocation[length];
                path[length - 1] = destination;
                for (int cell = current, i = length - 2; i >= 0; i--, cell = parents[cell] - 1)
                    path[i] = new ActorLocation(space, (cell % width + .5f) * step, (cell / width + .5f) * step, 0);
                return path;
            }

            for (int direction = 0; direction < 4; direction++)
            {
                int nx = x + (direction == 0 ? -1 : direction == 1 ? 1 : 0);
                int nz = z + (direction == 2 ? -1 : direction == 3 ? 1 : 0);
                if ((uint)nx >= width || (uint)nz >= height) continue;
                int next = nz * width + nx;
                if (parents[next] != 0 || !BuildingWorld.Segment(town, space, rx, rz,
                        (nx + .5f) * step, (nz + .5f) * step, 0)) continue;
                parents[next] = (ushort)(current + 1);
                queue[back++] = (ushort)next;
            }
        }
        return null;
    }
}
