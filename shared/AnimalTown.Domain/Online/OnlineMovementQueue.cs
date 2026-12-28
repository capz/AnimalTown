namespace AnimalTown.Online;

// Reliable ordered delivery lets the server retire whole batches. Never
// acknowledge a partially simulated batch, or the client would replay it twice.
public sealed class OnlineMovementQueue
{
    const int Capacity = OnlineMovementPrediction.Capacity;
    readonly OnlineMovementInput[] inputs = new OnlineMovementInput[Capacity];
    readonly byte[] lengths = new byte[Capacity];
    readonly uint[] sequences = new uint[Capacity];
    int head, count;
    long lastTime = -1;
    int credit;
    public bool SupportsSocial {get;private set;}
    byte social;
    long expires;
    public byte SocialAt(long now)=>now<expires?social:(byte)0;

    public bool Enqueue(byte[] frame, OnlineFrameHeader header)
    {
        int steps = (header.PayloadLength - 1) / OnlineWire.InputSize;
        if (header.Type != OnlineFrameType.MovementBatch || header.Sequence == 0 ||
            steps < 1 || steps > OnlineMovementPrediction.BatchLimit || steps > Capacity - count ||
            header.PayloadLength != 1 + steps * OnlineWire.InputSize ||
            frame.Length < OnlineWire.HeaderSize + header.PayloadLength) return false;
        int at = OnlineWire.HeaderSize + 1;
        int tail = (head + count) % Capacity;
        for (int i = 0; i < steps; i++)
        {
            sbyte x = unchecked((sbyte)frame[at++]), z = unchecked((sbyte)frame[at++]);
            byte run = frame[at++];
            if (x == sbyte.MinValue || z == sbyte.MinValue || (run > 1 && (run < 128 || run > 155))) return false;
            inputs[(tail + i) % Capacity] = new OnlineMovementInput(x, z, (run & 1)!=0, (byte)((run & 127)>>1));
        }
        SupportsSocial = frame[at-1]>=128;
        lengths[tail] = (byte)steps;
        sequences[tail] = header.Sequence;
        count += steps;
        return true;
    }

    public void Clear()
    {
        head = count = 0; social = 0;
    }

    public void Advance(long now, GameState world, int room, ref float x, ref float z,
        ref ushort facing, ref uint applied)
    {
        // Milliseconds x 30 keeps fractional ticks. Cap catch-up after stalls
        // and idle time. Incoming packets never supply their own time delta.
        const int limit = 1000 * OnlineMovementPrediction.BatchLimit;
        if (lastTime < 0) credit = 2000;
        else if (now > lastTime) credit = (int)Math.Min(limit, credit + (now - lastTime) * 30);
        lastTime = Math.Max(lastTime, now);
        while (count > 0 && credit >= lengths[head] * 1000)
        {
            int steps = lengths[head];
            for (int i = 0; i < steps; i++)
                if (OnlineMovementRules.Step(world, room, inputs[(head + i) % Capacity], ref x, ref z, out float yaw))
                    facing = unchecked((ushort)((int)(yaw * (65536f / (2 * Math.PI)))));
            social = inputs[(head+steps-1)%Capacity].Social;
            expires = now+1200;
            applied = sequences[head];
            credit -= steps * 1000;
            head = (head + steps) % Capacity;
            count -= steps;
        }
    }
}
