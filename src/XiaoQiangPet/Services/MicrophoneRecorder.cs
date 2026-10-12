using System.IO;
using System.Runtime.InteropServices;

namespace XiaoQiangPet.Services;

/// <summary>Records 16 kHz mono PCM via WinMM waveIn (no third-party audio package).</summary>
public static class MicrophoneRecorder
{
    public const int SampleRate = 16000;
    private const int BitsPerSample = 16;
    private const int Channels = 1;
    private const int BufferMilliseconds = 100;
    private const int BufferCount = 8;
    private const uint WaveMapper = 0xFFFFFFFF;
    private const uint CallbackFunction = 0x00030000;
    private const uint WimData = 0x3C0;
    private const uint WhdrPrepared = 0x00000002;

    public static async Task<byte[]> RecordPcm16kMonoAsync(TimeSpan maxDuration, CancellationToken cancellationToken)
    {
        var buffer = new MemoryStream();
        var writeLock = new object();
        var blockAlign = Channels * BitsPerSample / 8;
        var averageBytesPerSecond = SampleRate * blockAlign;
        var bufferSize = Math.Max(averageBytesPerSecond * BufferMilliseconds / 1000, blockAlign * 32);
        bufferSize -= bufferSize % blockAlign;

        var format = new WaveFormatEx
        {
            wFormatTag = 1,
            nChannels = (ushort)Channels,
            nSamplesPerSec = (uint)SampleRate,
            nAvgBytesPerSec = (uint)averageBytesPerSecond,
            nBlockAlign = (ushort)blockAlign,
            wBitsPerSample = (ushort)BitsPerSample,
            cbSize = 0
        };

        var headerPtrs = new IntPtr[BufferCount];
        var dataPtrs = new IntPtr[BufferCount];
        IntPtr waveIn = IntPtr.Zero;
        var recording = true;
        var callbacks = 0;
        var requeueErrors = 0;

        void OnWaveIn(IntPtr hwi, uint msg, IntPtr instance, IntPtr param1, IntPtr param2)
        {
            if (msg != WimData || param1 == IntPtr.Zero || !recording) return;
            Interlocked.Increment(ref callbacks);
            var header = Marshal.PtrToStructure<WaveHeader>(param1);
            if (header.dwBytesRecorded > 0 && header.lpData != IntPtr.Zero)
            {
                var chunk = new byte[header.dwBytesRecorded];
                Marshal.Copy(header.lpData, chunk, 0, chunk.Length);
                lock (writeLock)
                {
                    buffer.Write(chunk, 0, chunk.Length);
                }
            }

            // Keep WHDR_PREPARED; clearing dwFlags stops further capture after the first 4 buffers.
            if (waveIn != IntPtr.Zero && recording)
            {
                var addResult = waveInAddBuffer(waveIn, param1, (uint)Marshal.SizeOf<WaveHeader>());
                if (addResult != 0) Interlocked.Increment(ref requeueErrors);
            }
        }

        WaveInProc callback = OnWaveIn;
        var result = waveInOpen(out waveIn, WaveMapper, ref format, callback, IntPtr.Zero, CallbackFunction);
        if (result != 0)
        {
            throw new AliyunSpeechException($"无法打开麦克风录音设备（waveIn 错误 {result}）。请检查系统默认输入设备。");
        }

        try
        {
            var headerSize = (uint)Marshal.SizeOf<WaveHeader>();
            for (var i = 0; i < BufferCount; i++)
            {
                dataPtrs[i] = Marshal.AllocHGlobal(bufferSize);
                headerPtrs[i] = Marshal.AllocHGlobal((int)headerSize);
                var header = new WaveHeader
                {
                    lpData = dataPtrs[i],
                    dwBufferLength = (uint)bufferSize,
                    dwFlags = 0
                };
                Marshal.StructureToPtr(header, headerPtrs[i], false);
                result = waveInPrepareHeader(waveIn, headerPtrs[i], headerSize);
                if (result != 0) throw new AliyunSpeechException($"准备录音缓冲失败（{result}）。");
                // Ensure prepared flag is visible (waveInPrepareHeader should set it).
                var prepared = Marshal.PtrToStructure<WaveHeader>(headerPtrs[i]);
                if ((prepared.dwFlags & WhdrPrepared) == 0)
                {
                    throw new AliyunSpeechException("录音缓冲未正确准备。");
                }

                result = waveInAddBuffer(waveIn, headerPtrs[i], headerSize);
                if (result != 0) throw new AliyunSpeechException($"提交录音缓冲失败（{result}）。");
            }

            result = waveInStart(waveIn);
            if (result != 0) throw new AliyunSpeechException($"开始录音失败（{result}）。");
            VoiceLog.Write("开始麦克风录音（阿里云）。");

            try
            {
                await Task.Delay(maxDuration, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // User stopped early; keep recorded audio.
            }

            recording = false;
            waveInStop(waveIn);
            // Give the last WIM_DATA callbacks a moment before reset/free.
            await Task.Delay(80).ConfigureAwait(false);
            waveInReset(waveIn);
        }
        finally
        {
            recording = false;
            var headerSize = (uint)Marshal.SizeOf<WaveHeader>();
            for (var i = 0; i < BufferCount; i++)
            {
                if (headerPtrs[i] != IntPtr.Zero)
                {
                    try { waveInUnprepareHeader(waveIn, headerPtrs[i], headerSize); } catch { }
                    Marshal.FreeHGlobal(headerPtrs[i]);
                }

                if (dataPtrs[i] != IntPtr.Zero)
                {
                    Marshal.FreeHGlobal(dataPtrs[i]);
                }
            }

            if (waveIn != IntPtr.Zero)
            {
                waveInClose(waveIn);
            }

            GC.KeepAlive(callback);
        }

        lock (writeLock)
        {
            var pcm = buffer.ToArray();
            var peak = PeakAmplitude(pcm);
            VoiceLog.Write(
                $"麦克风录音结束，字节={pcm.Length}，约{pcm.Length / (double)averageBytesPerSecond:0.00}秒，" +
                $"回调={callbacks}，回填失败={requeueErrors}，峰值={peak}");
            if (pcm.Length < averageBytesPerSecond / 2)
            {
                throw new AliyunSpeechException(
                    $"录音过短（约 {pcm.Length / (double)averageBytesPerSecond:0.0} 秒）。请再试一次，说完再点停止。");
            }

            if (peak < 200)
            {
                throw new AliyunSpeechException(
                    "麦克风几乎没有声音。请检查系统默认输入设备、音量，以及是否选中了静音。");
            }

            return pcm;
        }
    }

    private static int PeakAmplitude(byte[] pcm)
    {
        var peak = 0;
        for (var i = 0; i + 1 < pcm.Length; i += 2)
        {
            var sample = (short)(pcm[i] | (pcm[i + 1] << 8));
            var abs = sample == short.MinValue ? short.MaxValue : Math.Abs(sample);
            if (abs > peak) peak = abs;
        }

        return peak;
    }

    private delegate void WaveInProc(IntPtr hwi, uint uMsg, IntPtr dwInstance, IntPtr dwParam1, IntPtr dwParam2);

    [StructLayout(LayoutKind.Sequential)]
    private struct WaveFormatEx
    {
        public ushort wFormatTag;
        public ushort nChannels;
        public uint nSamplesPerSec;
        public uint nAvgBytesPerSec;
        public ushort nBlockAlign;
        public ushort wBitsPerSample;
        public ushort cbSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WaveHeader
    {
        public IntPtr lpData;
        public uint dwBufferLength;
        public uint dwBytesRecorded;
        public IntPtr dwUser;
        public uint dwFlags;
        public uint dwLoops;
        public IntPtr lpNext;
        public IntPtr reserved;
    }

    [DllImport("winmm.dll", EntryPoint = "waveInOpen")]
    private static extern int waveInOpen(out IntPtr phwi, uint uDeviceID, ref WaveFormatEx pwfx, WaveInProc dwCallback, IntPtr dwInstance, uint dwFlags);

    [DllImport("winmm.dll")]
    private static extern int waveInPrepareHeader(IntPtr hwi, IntPtr pwh, uint cbwh);

    [DllImport("winmm.dll")]
    private static extern int waveInUnprepareHeader(IntPtr hwi, IntPtr pwh, uint cbwh);

    [DllImport("winmm.dll")]
    private static extern int waveInAddBuffer(IntPtr hwi, IntPtr pwh, uint cbwh);

    [DllImport("winmm.dll")]
    private static extern int waveInStart(IntPtr hwi);

    [DllImport("winmm.dll")]
    private static extern int waveInStop(IntPtr hwi);

    [DllImport("winmm.dll")]
    private static extern int waveInReset(IntPtr hwi);

    [DllImport("winmm.dll")]
    private static extern int waveInClose(IntPtr hwi);
}
