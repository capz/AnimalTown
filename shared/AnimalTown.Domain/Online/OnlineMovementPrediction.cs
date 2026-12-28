namespace AnimalTown.Online;

// One ring per connection. A zero sequence marks a step still waiting for the
// WebSocket writer. A partially written frame owns its sequence until receipt.
public sealed class OnlineMovementPrediction
{
    public const int Capacity = 60, BatchLimit = 6;
    readonly OnlineMovementInput[] inputs = new OnlineMovementInput[Capacity];
    readonly uint[] sequences = new uint[Capacity];
    int head, count, sent, room;
    uint acknowledged;
    bool ready;
    float offsetX, offsetZ;
    long correctedAt;

    public bool SocialEnabled;
    public bool Full => count == Capacity;
    public int Unsent => count - sent;

    public void Reset()
    {
        ready = false;
        head = count = sent = 0;
        acknowledged = 0;
        offsetX = offsetZ = 0;
    }

    public bool Predict(GameState world, OnlineMovementInput input)
    {
        if (!ready || world.Space != room || count == Capacity) return false;
        int index = (head + count++) % Capacity;
        inputs[index] = input;
        sequences[index] = 0;
        if (!OnlineMovementRules.Step(world, room, input, ref world.X, ref world.Z, out float yaw)) return false;
        world.Facing = yaw;
        return true;
    }

    public int WriteBatch(byte[] output, uint epoch, uint sequence)
    {
        int steps = Math.Min(Unsent, BatchLimit);
        int length = 1 + steps * OnlineWire.InputSize;
        if (steps == 0 || sequence == 0 || output.Length < OnlineWire.HeaderSize + length ||
            !OnlineWire.TryWriteHeader(output, 0, output.Length,
                new OnlineFrameHeader(OnlineFrameType.MovementBatch, length, epoch, sequence))) return 0;
        int at = OnlineWire.HeaderSize;
        output[at++] = (byte)room;
        for (int i = 0; i < steps; i++)
        {
            int index = (head + sent++) % Capacity;
            sequences[index] = sequence;
            var input = inputs[index];
            output[at++] = unchecked((byte)input.X);
            output[at++] = unchecked((byte)input.Z);
            int presence = SocialEnabled ? 128 | (input.Social << 1) : 0;
            output[at++] = (byte)(presence | (input.Run ? 1 : 0));
        }
        return at;
    }

    public void Reconcile(GameState world, OnlineActorPosition pose, long now)
    {
        if (ready && pose.AcknowledgedInput < acknowledged) return;
        bool reset = !ready || pose.Room != room || world.Space != room;
        if (reset) Reset();
        else if (pose.AcknowledgedInput == acknowledged && pose.X == lastX && pose.Z == lastZ &&
                 pose.Facing == lastFacing) return;

        lastX = pose.X; lastZ = pose.Z; lastFacing = pose.Facing;
        acknowledged = pose.AcknowledgedInput;
        while (sent > 0 && sequences[head] <= acknowledged)
        {
            head = (head + 1) % Capacity;
            count--; sent--;
        }
        float oldX = world.X, oldZ = world.Z;
        float x = pose.X / 65536f, z = pose.Z / 65536f;
        world.Space = room = pose.Room;
        world.Facing = pose.Facing * (6.2831853f / 65536f);
        ready = true;
        for (int i = 0; i < count; i++)
            if (OnlineMovementRules.Step(world, room, inputs[(head + i) % Capacity], ref x, ref z, out float yaw))
                world.Facing = yaw;

        world.X = x; world.Z = z;
        if (reset || (oldX == x && oldZ == z)) return;
        float remaining = Remaining(now);
        offsetX = oldX - x + offsetX * remaining;
        offsetZ = oldZ - z + offsetZ * remaining;
        correctedAt = now;
        if (offsetX * offsetX + offsetZ * offsetZ > 1) offsetX = offsetZ = 0;
    }

    int lastX, lastZ;
    ushort lastFacing;
    float Remaining(long now) => Math.Clamp(1 - (now - correctedAt) / 100000f, 0, 1);

    // Clock.Timestamp is in microseconds. Never feed this offset back into a step.
    public bool Display(GameState world, long now, out float x, out float z)
    {
        float remaining = Remaining(now);
        x = world.X + offsetX * remaining;
        z = world.Z + offsetZ * remaining;
        if (world.Space != room || (x == world.X && z == world.Z)) return false;
        if (BuildingWorld.Segment(world, room, world.X, world.Z, x, z)) return true;
        offsetX = offsetZ = 0;
        return false;
    }
}
