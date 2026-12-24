using System.Buffers.Binary;

// One 8-byte DSP frame per channel. Keep reconstructed history between frames,
// including at ARAM page boundaries. The SDK sets these coefficients in audio_aram.c.
internal static class DspAdpcm
{
    static readonly (int A, int B)[] Predictors =
    [
        (0,0), (2048,0), (4096,-2048), (3584,-1536),
        (3072,-1024), (1536,0), (3840,-1824), (1856,-896)
    ];

    // Expand existing compressed imports during cooking, never on the console.
    // Match the SDK's signed Q11 predictor, rounding and saturation exactly.
    public static void Decode(ReadOnlySpan<byte> data, Span<byte> stereo)
    {
        for (int channel = 0; channel < 2; channel++)
        {
            int h1 = 0, h2 = 0;
            for (int i = 0; i < stereo.Length / 4; i++)
            {
                var frame = data.Slice(i / 14 * 16 + channel * 8, 8);
                var (a, b) = Predictors[frame[0] >> 4];
                int pair = frame[1 + i % 14 / 2];
                int n = (i & 1) == 0 ? pair >> 4 : pair & 15;
                if (n >= 8) n -= 16;
                int value = (n << (frame[0] & 15)) + ((a * h1 + b * h2 + 1024) >> 11);
                h2 = h1;
                h1 = Math.Clamp(value, short.MinValue, short.MaxValue);
                BinaryPrimitives.WriteInt16BigEndian(stereo.Slice(i * 4 + channel * 2), (short)h1);
            }
        }
    }

    public static void Encode(ReadOnlySpan<byte> stereo, Span<byte> data)
    {
        Span<int> samples = stackalloc int[14];
        for (int channel = 0; channel < 2; channel++)
        {
            int h1 = 0, h2 = 0;
            for (int first = 0; first < stereo.Length / 4; first += 14)
            {
                int count = Math.Min(14, stereo.Length / 4 - first);
                for (int i = 0; i < count; i++)
                    samples[i] = BinaryPrimitives.ReadInt16BigEndian(stereo.Slice((first + i) * 4 + 2 * channel));
                EncodeFrame(samples[..count], data.Slice(first / 14 * 16 + 8 * channel, 8), ref h1, ref h2);
            }
        }
    }

    static void EncodeFrame(ReadOnlySpan<int> samples, Span<byte> frame, ref int h1, ref int h2)
    {
        long best = long.MaxValue;
        int previous = h1, older = h2;
        Span<byte> candidate = stackalloc byte[8];
        for (int predictor = 0; predictor < Predictors.Length; predictor++)
        {
            var (a, b) = Predictors[predictor];
            // Estimate the residual range, then test nearby quantizers against
            // the decoder's actual (rounded, clamped) history.
            int x = previous, y = older, peak = 0;
            foreach (int sample in samples)
            {
                peak = Math.Max(peak, Math.Abs(sample - ((a * x + b * y + 1024) >> 11)));
                y = x;
                x = sample;
            }
            int shift = 0;
            while (shift < 13 && (7 << shift) < peak) shift++;
            for (int exp = Math.Max(0, shift - 1); exp <= Math.Min(13, shift + 1); exp++)
            {
                x = previous;
                y = older;
                long error = 0;
                candidate.Clear();
                candidate[0] = (byte)(predictor * 16 + exp);
                for (int i = 0; i < samples.Length; i++)
                {
                    int prediction = (a * x + b * y + 1024) >> 11;
                    int residual = samples[i] - prediction;
                    int nibble = Math.Clamp((residual + ((1 << exp) >> 1)) >> exp, -8, 7);
                    candidate[1 + i / 2] |= (byte)((nibble & 15) << ((1 - i % 2) * 4));
                    y = x;
                    x = Math.Clamp(prediction + (nibble << exp), short.MinValue, short.MaxValue);
                    long delta = samples[i] - x;
                    error += delta * delta;
                    if (error >= best) break;
                }
                if (error >= best) continue;
                best = error;
                candidate.CopyTo(frame);
                h1 = x;
                h2 = y;
                if (best == 0) return;
            }
        }
    }
}
