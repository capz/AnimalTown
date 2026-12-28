using AnimalTown;
using AnimalTown.Online;

static void Require(bool ok, string message)
{
    if (!ok) throw new Exception(message);
}

static GameState Grass()
{
    var state = new GameState(7);
    Array.Fill(state.Town.Tiles, (byte)Terrain.Grass);
    state.Town.GroundCount = 0;
    return state;
}

static OnlineActorPosition Pose(float x, float z, uint ack, ushort facing = 0, byte room = 0)
    => new(0, room, (int)(x * 65536), (int)(z * 65536), facing, ack);

var right = new OnlineMovementInput(127, 0, true);
var left = new OnlineMovementInput(-127, 0, false);
foreach (int delay in new[] { 0, 1, 3, 6 })
{
    var client = Grass();
    var server = Grass();
    var prediction = new OnlineMovementPrediction();
    var queue = new OnlineMovementQueue();
    var wire = new Wire();
    using var pump = new OnlinePosePump(wire, new byte[32], 0, null, prediction);
    var random = new Random(123);
    var snapshots = new Queue<(int due, byte[] frame)>();
    var requests = new Queue<(int due, byte[] frame)>();
    float x = 50.5f, z = 50.5f;
    uint applied = 0, update = 0;
    ushort facing = 0;
    var welcome = new byte[12];
    OnlineWire.TryWriteHeader(welcome, 0, 12, new(OnlineFrameType.Pong, 0, 1, 0));
    wire.Receive(welcome);
    prediction.Reconcile(client, Pose(x, z, 0), 0);
    for (int tick = 0; tick < 240; tick++)
    {
        long now = tick * 1000L / 30;
        if (tick < 180)
        {
            float before = client.X;
            prediction.Predict(client, tick < 80 ? right : tick < 150 ? left : default);
            Require(tick < 80 ? client.X > before : tick < 150 ? client.X < before : client.X == before,
                "Immediate run, reversal or stop failed");
        }
        while (snapshots.TryPeek(out var snapshot) && snapshot.due <= tick)
            wire.Receive(snapshots.Dequeue().frame);
        pump.Pump(now);
        Require(!pump.Closed, "Unexpected disconnect");
        if (pump.TryGetActor(0, now, out var pose))
        {
            float before = client.X;
            prediction.Reconcile(client, pose, now * 1000);
            Require(client.X == before && !prediction.Display(client, now * 1000, out _, out _),
                "A delayed confirmation moved the player");
        }
        while (wire.Sent.TryDequeue(out var frame))
            requests.Enqueue((tick + delay + random.Next(2), frame));
        while (requests.TryPeek(out var request) && request.due <= tick)
        {
            var frame = requests.Dequeue().frame;
            Require(OnlineWire.ReadFrame(frame, 0, frame.Length, out var header, out _) == OnlineFrameRead.Complete &&
                queue.Enqueue(frame, header), "Invalid movement batch");
        }
        queue.Advance(now, server, 0, ref x, ref z, ref facing, ref applied);
        if (tick % 3 != 0 || random.Next(20) == 0) continue;
        var reply = new byte[28];
        OnlineWire.TryWritePosition(reply, 0, reply.Length, 1, ++update, Pose(x, z, applied, facing));
        snapshots.Enqueue((tick + delay + random.Next(2), reply));
        if (tick % 15 == 0) snapshots.Enqueue((tick + delay + 5, reply));
    }
    Require(applied > 0 && prediction.Unsent == 0 && client.X == x && client.Z == z &&
        facing == 49152 && Math.Abs(Math.Sin(client.Facing) + 1) < .0001, "Stop failed to converge");
}

var world = Grass();
var local = new OnlineMovementPrediction();
local.Reconcile(world, Pose(50, 50, 0), 0);
local.Predict(world, right);
var bytes = new byte[64];
int length = local.WriteBatch(bytes, 1, 1);
float predicted = world.X;
local.Reconcile(world, Pose(50, 50, 1), 1000);
Require(world.X == 50 && local.Display(world, 1000, out float first, out _) && first == predicted,
    "Correction must update simulation immediately and preserve display");
local.Reconcile(world, Pose(50, 50, 1), 51000);
Require(local.Display(world, 51000, out float half, out _) && Math.Abs(half - (50 + predicted) / 2) < .00001 &&
    !local.Display(world, 101000, out _, out _), "Correction did not decay over 100 ms");
local.Predict(world, left);
local.Reconcile(world, Pose(2, 2, 2, room: 1), 110000);
local.Reconcile(world, Pose(51, 50, 1), 120000);
Require(world.Space == 1 && world.X == 2 && local.Unsent == 0, "Old room movement survived transfer");
local.Reset();
Require(!local.Predict(world, right), "Reconnect moved before baseline");
local.Reconcile(world, Pose(50, 50, 0), 0);
for (int i = 0; i < 60; i++) local.Predict(world, default);
Require(local.Full && !local.Predict(world, right) && world.X == 50, "Prediction overflow");

// A late collision update invalidates a predicted step. The display must
// never blend through water, even for an error under one metre.
local.Reset();
local.Reconcile(world, Pose(2.98f, 2.5f, 0), 0);
local.Predict(world, right);
Require(world.X > 3, "Fixture must initially allow movement");
local.WriteBatch(bytes, 1, 1);
world.Town.SetTerrain(3, 2, Terrain.Water);
local.Reconcile(world, Pose(2.98f, 2.5f, 1), 1000);
Require(world.X < 3 && !local.Display(world, 1000, out _, out _), "Smoothed across a barrier");

var budget = new OnlineMovementQueue();
float sx = 50, sz = 50;
uint ack = 0;
ushort yaw = 0;
for (uint sequence = 1; sequence <= 4; sequence++)
{
    OnlineWire.TryWriteHeader(bytes, 0, length, new(OnlineFrameType.MovementBatch, length - 12, 1, sequence));
    OnlineWire.TryReadHeader(bytes, 0, length, out var header);
    Require(budget.Enqueue(bytes, header), "Batch rejected");
    budget.Advance(0, world, 0, ref sx, ref sz, ref yaw, ref ack);
}
Require(ack == 2, "Burst granted extra speed");
budget.Advance(67, world, 0, ref sx, ref sz, ref yaw, ref ack);
Require(ack == 4, "Deferred steps stranded");
bytes[length - 1] = 2;
OnlineWire.TryReadHeader(bytes, 0, length, out var invalid);
Require(!budget.Enqueue(bytes, invalid), "Invalid run flag accepted");
var presence = new OnlineMovementQueue();
bytes[length-1] = 130;
Require(presence.Enqueue(bytes,invalid)&&presence.SupportsSocial,"Typing flag");
presence.Advance(100,world,0,ref sx,ref sz,ref yaw,ref ack);
Require(presence.SocialAt(101)==1&&presence.SocialAt(1300)==0,"Typing timeout");
var socialFrame=new byte[OnlineWire.HeaderSize+OnlineWire.PositionSize];
Require(OnlineWire.TryWritePosition(socialFrame,0,socialFrame.Length,1,1,new OnlineActorPosition(2,0,0,0,0,1,13))
    && OnlineWire.TryReadPosition(socialFrame,0,socialFrame.Length,out _,out var decodedSocial)
    && decodedSocial.Slot==2&&decodedSocial.Social==13,"Reaction round trip");
Console.WriteLine("Movement prediction, delayed snapshots, replay, correction, room reset and speed limits passed.");

sealed class Wire : IOnlinePoseStream
{
    readonly Queue<byte> inbound = new();
    public readonly Queue<byte[]> Sent = new();
    public void Receive(byte[] frame) { foreach (byte value in frame) inbound.Enqueue(value); }
    public int TryRead(byte[] buffer, int offset, int count)
    {
        if (inbound.Count == 0) return -1;
        int n = Math.Min(inbound.Count, count);
        for (int i = 0; i < n; i++) buffer[offset + i] = inbound.Dequeue();
        return n;
    }
    public int TryWrite(byte[] buffer, int offset, int count)
    {
        if (buffer[offset + 1] == (byte)OnlineFrameType.MovementBatch)
            Sent.Enqueue(buffer.AsSpan(offset, count).ToArray());
        return count;
    }
}
