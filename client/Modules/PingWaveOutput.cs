using System;
using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace pitTeam.Modules
{
    // Called on a worker with managed PCM only. Synchronous playback keeps the
    // buffer pinned for its entire lifetime without blocking Unity's main thread.
    internal static class PingWaveOutput
    {
        private const uint Memory = 0x0004;
        private const uint NoDefault = 0x0002;
        private const uint NoStop = 0x0010;

        [DllImport("winmm.dll", ExactSpelling = true)]
        private static extern bool PlaySoundW(byte[] wave, IntPtr module, uint flags);

        internal static bool Play(float[] samples, int rate, float volume, float pan) =>
            PlaySoundW(EncodeStereo(samples, rate, volume, pan), IntPtr.Zero, Memory | NoDefault | NoStop);

        internal static byte[] EncodeStereo(float[] samples, int rate, float volume, float pan)
        {
            int bytes = checked(samples.Length * sizeof(short));
            var wave = new byte[44 + bytes];
            "RIFF"u8.CopyTo(wave);
            BinaryPrimitives.WriteInt32LittleEndian(wave.AsSpan(4), bytes + 36);
            "WAVEfmt "u8.CopyTo(wave.AsSpan(8));
            BinaryPrimitives.WriteInt32LittleEndian(wave.AsSpan(16), 16);
            BinaryPrimitives.WriteInt16LittleEndian(wave.AsSpan(20), 1);
            BinaryPrimitives.WriteInt16LittleEndian(wave.AsSpan(22), 2);
            BinaryPrimitives.WriteInt32LittleEndian(wave.AsSpan(24), rate);
            BinaryPrimitives.WriteInt32LittleEndian(wave.AsSpan(28), rate * 4);
            BinaryPrimitives.WriteInt16LittleEndian(wave.AsSpan(32), 4);
            BinaryPrimitives.WriteInt16LittleEndian(wave.AsSpan(34), 16);
            "data"u8.CopyTo(wave.AsSpan(36));
            BinaryPrimitives.WriteInt32LittleEndian(wave.AsSpan(40), bytes);
            float left = volume * Math.Clamp(1f - pan, 0f, 1f);
            float right = volume * Math.Clamp(1f + pan, 0f, 1f);
            for (int i = 0; i < samples.Length; i++)
            {
                float sample = samples[i] * ((i & 1) == 0 ? left : right);
                BinaryPrimitives.WriteInt16LittleEndian(wave.AsSpan(44 + 2 * i),
                    (short)(Math.Clamp(sample, -1f, 1f) * short.MaxValue));
            }
            return wave;
        }
    }
}
