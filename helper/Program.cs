using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace WasapiShazam
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            Console.OutputEncoding = new UTF8Encoding(false);

            string source = "loopback";
            int durationSec = 5;
            string wavPath = null;

            try
            {
                for (int i = 0; i < args.Length; i++)
                {
                    string a = args[i];
                    if (a == "--source" && i + 1 < args.Length)
                    {
                        source = args[++i].Trim().ToLowerInvariant();
                    }
                    else if (a == "--duration" && i + 1 < args.Length)
                    {
                        int parsed;
                        if (int.TryParse(args[++i], NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed))
                        {
                            durationSec = parsed;
                        }
                    }
                    else if (a == "--wav" && i + 1 < args.Length)
                    {
                        wavPath = args[++i];
                    }
                }

                if (durationSec < 2) durationSec = 2;
                if (durationSec > 12) durationSec = 12;

                if (source != "loopback" && source != "mic")
                {
                    WriteError("Invalid --source value. Expected 'loopback' or 'mic'.");
                    return 1;
                }

                short[] pcm16k;
                int inputSampleRate;
                int inputChannels;

                if (!string.IsNullOrEmpty(wavPath))
                {
                    pcm16k = WavReader.ReadAs16kMono(wavPath, out inputSampleRate, out inputChannels);
                }
                else
                {
                    float[] monoFloat = WasapiRecorder.CaptureMono(source, durationSec, out inputSampleRate, out inputChannels);
                    pcm16k = AudioResampler.ResampleTo16kInt16(monoFloat, inputSampleRate);
                }

                double rms = ComputeRms(pcm16k);
                int sampleMs = (int)((float)pcm16k.Length / 16000.0f * 1000.0f);

                if (pcm16k.Length < 2048)
                {
                    WriteSuccess(string.Empty, sampleMs, rms, 0, inputSampleRate, inputChannels);
                    return 0;
                }

                int peakCount;
                byte[] signatureBytes = ShazamSignatureGenerator.CreateSignature(pcm16k, out peakCount);
                string dataUri = "data:audio/vnd.shazam.sig;base64," + Convert.ToBase64String(signatureBytes);

                WriteSuccess(dataUri, sampleMs, rms, peakCount, inputSampleRate, inputChannels);
                return 0;
            }
            catch (Exception ex)
            {
                WriteError(ex.Message);
                return 1;
            }
        }

        private static double ComputeRms(short[] samples)
        {
            if (samples == null || samples.Length == 0) return 0.0;
            double sumSq = 0.0;
            for (int i = 0; i < samples.Length; i++)
            {
                double v = samples[i] / 32768.0;
                sumSq += v * v;
            }
            return Math.Sqrt(sumSq / samples.Length);
        }

        private static void WriteSuccess(string uri, int sampleMs, double rms, int peakCount, int sampleRate, int channels)
        {
            var sb = new StringBuilder();
            sb.Append("{\"ok\":true");
            sb.Append(",\"uri\":\"").Append(EscapeJson(uri)).Append("\"");
            sb.Append(",\"sampleMs\":").Append(sampleMs.ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"rms\":").Append(rms.ToString("0.######", CultureInfo.InvariantCulture));
            sb.Append(",\"peakCount\":").Append(peakCount.ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"sampleRate\":").Append(sampleRate.ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"channels\":").Append(channels.ToString(CultureInfo.InvariantCulture));
            sb.Append("}");
            Console.WriteLine(sb.ToString());
        }

        private static void WriteError(string error)
        {
            var sb = new StringBuilder();
            sb.Append("{\"ok\":false,\"error\":\"");
            sb.Append(EscapeJson(error ?? "Unknown error"));
            sb.Append("\"}");
            Console.WriteLine(sb.ToString());
        }

        private static string EscapeJson(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            var sb = new StringBuilder(s.Length + 8);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                switch (c)
                {
                    case '\\': sb.Append("\\\\"); break;
                    case '"': sb.Append("\\\""); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20)
                        {
                            sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        }
                        else
                        {
                            sb.Append(c);
                        }
                        break;
                }
            }
            return sb.ToString();
        }
    }

    internal static class WavReader
    {
        public static short[] ReadAs16kMono(string path, out int sampleRate, out int channels)
        {
            if (!File.Exists(path))
            {
                throw new FileNotFoundException("WAV file not found.", path);
            }

            byte[] data = File.ReadAllBytes(path);
            if (data.Length < 44 || Encoding.ASCII.GetString(data, 0, 4) != "RIFF" || Encoding.ASCII.GetString(data, 8, 4) != "WAVE")
            {
                throw new InvalidDataException("Invalid WAV header.");
            }

            int pos = 12;
            ushort audioFormat = 1;
            ushort numChannels = 1;
            int sr = 16000;
            ushort bitsPerSample = 16;
            int dataOffset = -1;
            int dataSize = 0;

            while (pos + 8 <= data.Length)
            {
                string chunkId = Encoding.ASCII.GetString(data, pos, 4);
                int chunkSize = BitConverter.ToInt32(data, pos + 4);
                pos += 8;
                if (chunkSize < 0 || pos + chunkSize > data.Length) break;

                if (chunkId == "fmt " && chunkSize >= 16)
                {
                    audioFormat = BitConverter.ToUInt16(data, pos);
                    numChannels = BitConverter.ToUInt16(data, pos + 2);
                    sr = BitConverter.ToInt32(data, pos + 4);
                    bitsPerSample = BitConverter.ToUInt16(data, pos + 14);
                }
                else if (chunkId == "data")
                {
                    dataOffset = pos;
                    dataSize = chunkSize;
                    break;
                }

                pos += chunkSize + (chunkSize & 1);
            }

            if (dataOffset < 0 || numChannels == 0)
            {
                throw new InvalidDataException("Missing WAV fmt/data chunk.");
            }

            sampleRate = sr;
            channels = numChannels;

            int bytesPerSample = bitsPerSample / 8;
            int frameSize = bytesPerSample * numChannels;
            int frameCount = dataSize / frameSize;
            float[] mono = new float[frameCount];

            for (int f = 0; f < frameCount; f++)
            {
                double sum = 0.0;
                int framePos = dataOffset + f * frameSize;
                for (int c = 0; c < numChannels; c++)
                {
                    int off = framePos + c * bytesPerSample;
                    if (audioFormat == 3 && bitsPerSample == 32)
                    {
                        sum += BitConverter.ToSingle(data, off);
                    }
                    else if (bitsPerSample == 16)
                    {
                        sum += BitConverter.ToInt16(data, off) / 32768.0;
                    }
                    else if (bitsPerSample == 32)
                    {
                        sum += BitConverter.ToInt32(data, off) / 2147483648.0;
                    }
                    else
                    {
                        throw new NotSupportedException("Unsupported WAV bit depth: " + bitsPerSample);
                    }
                }
                mono[f] = (float)(sum / numChannels);
            }

            return AudioResampler.ResampleTo16kInt16(mono, sr);
        }
    }

    internal static class AudioResampler
    {
        public static short[] ResampleTo16kInt16(float[] mono, int sourceRate)
        {
            if (mono == null || mono.Length == 0 || sourceRate <= 0)
            {
                return new short[0];
            }

            if (sourceRate == 16000)
            {
                short[] direct = new short[mono.Length];
                for (int i = 0; i < mono.Length; i++)
                {
                    direct[i] = FloatToInt16(mono[i]);
                }
                return direct;
            }

            double ratio = (double)sourceRate / 16000.0;
            int outLen = (int)Math.Floor(mono.Length / ratio);
            if (outLen <= 0) return new short[0];

            short[] output = new short[outLen];
            const int lanczosA = 3;
            double cutoff = ratio > 1.0 ? 1.0 / ratio : 1.0;
            double radius = ratio > 1.0 ? lanczosA * ratio : lanczosA;

            for (int i = 0; i < outLen; i++)
            {
                double center = i * ratio;
                int start = Math.Max(0, (int)Math.Floor(center - radius));
                int end = Math.Min(mono.Length - 1, (int)Math.Ceiling(center + radius));

                double sum = 0.0;
                double weightSum = 0.0;
                for (int j = start; j <= end; j++)
                {
                    double x = j - center;
                    double w;
                    if (Math.Abs(x) < 1e-9)
                    {
                        w = 1.0;
                    }
                    else
                    {
                        double xScaled = x * cutoff;
                        double xWin = xScaled / lanczosA;
                        if (Math.Abs(xWin) >= 1.0) continue;
                        double piX = Math.PI * xScaled;
                        double piWin = Math.PI * xWin;
                        w = (Math.Sin(piX) / piX) * (Math.Sin(piWin) / piWin);
                    }
                    sum += mono[j] * w;
                    weightSum += w;
                }

                float sample = weightSum > 1e-12 ? (float)(sum / weightSum) : 0f;
                output[i] = FloatToInt16(sample);
            }

            return output;
        }

        private static short FloatToInt16(float sample)
        {
            if (sample >= 1.0f) return short.MaxValue;
            if (sample <= -1.0f) return short.MinValue;
            return (short)Math.Round(sample * 32767.0f);
        }
    }

    internal static class WasapiRecorder
    {
        private const int eRender = 0;
        private const int eCapture = 1;
        private const int eConsole = 0;
        private const int eMultimedia = 1;
        private const int CLSCTX_ALL = 23;
        private const int AUDCLNT_SHAREMODE_SHARED = 0;
        private const int AUDCLNT_STREAMFLAGS_LOOPBACK = 0x00020000;
        private const int AUDCLNT_BUFFERFLAGS_SILENT = 0x2;

        private static readonly Guid IID_IAudioClient = new Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2");
        private static readonly Guid IID_IAudioCaptureClient = new Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317");
        private static readonly Guid KSDATAFORMAT_SUBTYPE_PCM = new Guid("00000001-0000-0010-8000-00aa00389b71");
        private static readonly Guid KSDATAFORMAT_SUBTYPE_IEEE_FLOAT = new Guid("00000003-0000-0010-8000-00aa00389b71");

        [ComImport]
        [Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        private class MMDeviceEnumeratorComObject
        {
        }

        [ComImport]
        [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceEnumerator
        {
            [PreserveSig]
            int EnumAudioEndpoints(int dataFlow, int dwStateMask, out IntPtr ppDevices);

            [PreserveSig]
            int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice ppEndpoint);

            [PreserveSig]
            int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string pwstrId, out IMMDevice ppDevice);

            [PreserveSig]
            int RegisterEndpointNotificationCallback(IntPtr pClient);

            [PreserveSig]
            int UnregisterEndpointNotificationCallback(IntPtr pClient);
        }

        [ComImport]
        [Guid("D666063F-1587-4E43-81F1-B948E807363F")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDevice
        {
            [PreserveSig]
            int Activate(ref Guid iid, int dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);

            [PreserveSig]
            int OpenPropertyStore(int stgmAccess, out IntPtr ppProperties);

            [PreserveSig]
            int GetId([MarshalAs(UnmanagedType.LPWStr)] out string ppstrId);

            [PreserveSig]
            int GetState(out int pdwState);
        }

        [ComImport]
        [Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioClient
        {
            [PreserveSig]
            int Initialize(int ShareMode, int StreamFlags, long hnsBufferDuration, long hnsPeriodicity, IntPtr pFormat, ref Guid AudioSessionGuid);

            [PreserveSig]
            int GetBufferSize(out uint pNumBufferFrames);

            [PreserveSig]
            int GetStreamLatency(out long phnsLatency);

            [PreserveSig]
            int GetCurrentPadding(out uint pNumPaddingFrames);

            [PreserveSig]
            int IsFormatSupported(int ShareMode, IntPtr pFormat, out IntPtr ppClosestMatch);

            [PreserveSig]
            int GetMixFormat(out IntPtr ppDeviceFormat);

            [PreserveSig]
            int GetDevicePeriod(out long phnsDefaultDevicePeriod, out long phnsMinimumDevicePeriod);

            [PreserveSig]
            int Start();

            [PreserveSig]
            int Stop();

            [PreserveSig]
            int Reset();

            [PreserveSig]
            int SetEventHandle(IntPtr eventHandle);

            [PreserveSig]
            int GetService(ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object ppv);
        }

        [ComImport]
        [Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioCaptureClient
        {
            [PreserveSig]
            int GetBuffer(out IntPtr ppData, out uint pNumFramesToRead, out int pdwFlags, out ulong pu64DevicePosition, out ulong pu64QPCPosition);

            [PreserveSig]
            int ReleaseBuffer(uint numFramesRead);

            [PreserveSig]
            int GetNextPacketSize(out uint pNumFramesInNextPacket);
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct WAVEFORMATEX
        {
            public ushort wFormatTag;
            public ushort nChannels;
            public int nSamplesPerSec;
            public int nAvgBytesPerSec;
            public ushort nBlockAlign;
            public ushort wBitsPerSample;
            public ushort cbSize;
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct WAVEFORMATEXTENSIBLE
        {
            public WAVEFORMATEX Format;
            public ushort wValidBitsPerSample;
            public uint dwChannelMask;
            public Guid SubFormat;
        }

        private static void CheckHr(int hr, string op)
        {
            if (hr < 0)
            {
                throw new COMException(op + " failed with HRESULT 0x" + hr.ToString("X8", CultureInfo.InvariantCulture), hr);
            }
        }

        public static float[] CaptureMono(string source, int durationSec, out int sampleRate, out int channels)
        {
            IMMDeviceEnumerator enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
            IMMDevice device = null;
            IAudioClient audioClient = null;
            IAudioCaptureClient captureClient = null;
            IntPtr mixFormatPtr = IntPtr.Zero;

            try
            {
                int dataFlow = source == "mic" ? eCapture : eRender;
                int streamFlags = source == "mic" ? 0 : AUDCLNT_STREAMFLAGS_LOOPBACK;

                int hrDevice = source == "mic"
                    ? enumerator.GetDefaultAudioEndpoint(dataFlow, eConsole, out device)
                    : enumerator.GetDefaultAudioEndpoint(dataFlow, eMultimedia, out device);
                if (hrDevice < 0 && source != "mic")
                {
                    hrDevice = enumerator.GetDefaultAudioEndpoint(dataFlow, eConsole, out device);
                }
                CheckHr(hrDevice, "GetDefaultAudioEndpoint");

                Guid iidClient = IID_IAudioClient;
                object clientObj;
                CheckHr(device.Activate(ref iidClient, CLSCTX_ALL, IntPtr.Zero, out clientObj), "IMMDevice.Activate");
                audioClient = (IAudioClient)clientObj;

                CheckHr(audioClient.GetMixFormat(out mixFormatPtr), "GetMixFormat");
                WAVEFORMATEX wfx = (WAVEFORMATEX)Marshal.PtrToStructure(mixFormatPtr, typeof(WAVEFORMATEX));

                bool isFloat = false;
                if (wfx.wFormatTag == 3)
                {
                    isFloat = true;
                }
                else if (wfx.wFormatTag == 0xFFFE && wfx.cbSize >= 22)
                {
                    WAVEFORMATEXTENSIBLE ext = (WAVEFORMATEXTENSIBLE)Marshal.PtrToStructure(mixFormatPtr, typeof(WAVEFORMATEXTENSIBLE));
                    if (ext.SubFormat == KSDATAFORMAT_SUBTYPE_IEEE_FLOAT)
                    {
                        isFloat = true;
                    }
                    else if (ext.SubFormat != KSDATAFORMAT_SUBTYPE_PCM)
                    {
                        throw new NotSupportedException("Unsupported WASAPI SubFormat: " + ext.SubFormat);
                    }
                }
                else if (wfx.wFormatTag != 1)
                {
                    throw new NotSupportedException("Unsupported WASAPI wFormatTag: " + wfx.wFormatTag);
                }

                sampleRate = wfx.nSamplesPerSec;
                channels = wfx.nChannels;
                int bitsPerSample = wfx.wBitsPerSample;
                int blockAlign = wfx.nBlockAlign;

                Guid emptyGuid = Guid.Empty;
                CheckHr(audioClient.Initialize(AUDCLNT_SHAREMODE_SHARED, streamFlags, 10000000L, 0L, mixFormatPtr, ref emptyGuid), "IAudioClient.Initialize");

                Guid iidCapture = IID_IAudioCaptureClient;
                object captureObj;
                CheckHr(audioClient.GetService(ref iidCapture, out captureObj), "IAudioClient.GetService");
                captureClient = (IAudioCaptureClient)captureObj;

                List<float> monoSamples = new List<float>(sampleRate * durationSec);
                int targetSamples = sampleRate * durationSec;
                int timeoutMs = durationSec * 1000;

                CheckHr(audioClient.Start(), "IAudioClient.Start");
                try
                {
                    Stopwatch sw = Stopwatch.StartNew();
                    while (sw.ElapsedMilliseconds < timeoutMs && monoSamples.Count < targetSamples)
                    {
                        uint packetLength;
                        CheckHr(captureClient.GetNextPacketSize(out packetLength), "GetNextPacketSize");

                        if (packetLength == 0)
                        {
                            Thread.Sleep(10);
                            continue;
                        }

                        while (packetLength > 0)
                        {
                            IntPtr dataPtr;
                            uint numFrames;
                            int flags;
                            ulong devPos;
                            ulong qpcPos;

                            CheckHr(captureClient.GetBuffer(out dataPtr, out numFrames, out flags, out devPos, out qpcPos), "GetBuffer");
                            try
                            {
                                bool silent = (flags & AUDCLNT_BUFFERFLAGS_SILENT) != 0 || dataPtr == IntPtr.Zero;
                                if (silent)
                                {
                                    for (uint f = 0; f < numFrames; f++)
                                    {
                                        monoSamples.Add(0f);
                                    }
                                }
                                else
                                {
                                    int byteCount = (int)(numFrames * blockAlign);
                                    byte[] raw = new byte[byteCount];
                                    Marshal.Copy(dataPtr, raw, 0, byteCount);

                                    for (int f = 0; f < numFrames; f++)
                                    {
                                        double sum = 0.0;
                                        int frameOffset = f * blockAlign;
                                        for (int ch = 0; ch < channels; ch++)
                                        {
                                            if (isFloat && bitsPerSample == 32)
                                            {
                                                sum += BitConverter.ToSingle(raw, frameOffset + ch * 4);
                                            }
                                            else if (!isFloat && bitsPerSample == 16)
                                            {
                                                sum += BitConverter.ToInt16(raw, frameOffset + ch * 2) / 32768.0;
                                            }
                                            else if (!isFloat && bitsPerSample == 32)
                                            {
                                                sum += BitConverter.ToInt32(raw, frameOffset + ch * 4) / 2147483648.0;
                                            }
                                            else
                                            {
                                                throw new NotSupportedException("Unsupported WASAPI bitsPerSample: " + bitsPerSample);
                                            }
                                        }
                                        monoSamples.Add((float)(sum / channels));
                                    }
                                }
                            }
                            finally
                            {
                                CheckHr(captureClient.ReleaseBuffer(numFrames), "ReleaseBuffer");
                            }

                            CheckHr(captureClient.GetNextPacketSize(out packetLength), "GetNextPacketSize");
                        }
                    }
                }
                finally
                {
                    audioClient.Stop();
                }

                return monoSamples.ToArray();
            }
            finally
            {
                if (mixFormatPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(mixFormatPtr);
                if (captureClient != null) Marshal.ReleaseComObject(captureClient);
                if (audioClient != null) Marshal.ReleaseComObject(audioClient);
                if (device != null) Marshal.ReleaseComObject(device);
                if (enumerator != null) Marshal.ReleaseComObject(enumerator);
            }
        }
    }

    internal static class ShazamSignatureGenerator
    {
        private const int FrameLength = 2048;
        private const int HopLength = 128;
        private const int BinCount = FrameLength / 2 + 1;
        private const int HistoryLength = 256;

        private const int PeakLag = 45;
        private const int ReferenceLag = 48;

        private const int FirstPeakBin = 10;
        private const int LastPeakBin = 1014;
        private const double MinPeakPower = 1.0 / 64.0;

        private const uint RefinedBinHzNumerator = 125;
        private const uint RefinedBinHzDenominator = 1024;

        private static readonly double[] HannWindow = BuildHannWindow();
        private static readonly int[] SpreadBackLags = new int[] { 1, 3, 6 };
        private static readonly int[] FrequencyNeighbourDistances = new int[] { 2, 3, 6, 9 };
        private static readonly int[] TimeNeighbourDistances = new int[] { 4, 7, 14, 21, 28, 35, 42 };
        private static readonly uint[] Crc32Table = BuildCrc32Table();

        private struct FrequencyPeak
        {
            public uint Frame;
            public ushort Magnitude;
            public ushort RefinedBin;
        }

        private static double[] BuildHannWindow()
        {
            double[] w = new double[FrameLength];
            double period = FrameLength + 1;
            for (int i = 0; i < FrameLength; i++)
            {
                double s = Math.Sin(Math.PI * (i + 1) / period);
                w[i] = s * s;
            }
            return w;
        }

        private static uint[] BuildCrc32Table()
        {
            uint[] table = new uint[256];
            for (uint i = 0; i < 256; i++)
            {
                uint c = i;
                for (int j = 0; j < 8; j++)
                {
                    c = (c & 1) != 0 ? (0xEDB88320u ^ (c >> 1)) : (c >> 1);
                }
                table[i] = c;
            }
            return table;
        }

        private static uint ComputeCrc32(byte[] data, int offset, int length)
        {
            uint crc = 0xFFFFFFFFu;
            for (int i = offset; i < offset + length; i++)
            {
                crc = Crc32Table[(crc ^ data[i]) & 0xFF] ^ (crc >> 8);
            }
            return crc ^ 0xFFFFFFFFu;
        }

        private static int HistorySlot(int count, int lag)
        {
            return (count + HistoryLength - 1 - lag) % HistoryLength;
        }

        private static double LogMagnitude(double power)
        {
            return Math.Max(Math.Log(power), 1.0 / 64.0) * 1477.3 + 6144.0;
        }

        public static byte[] CreateSignature(short[] samples16k, out int totalPeakCount)
        {
            double[][] powerHistory = new double[HistoryLength][];
            double[][] spreadHistory = new double[HistoryLength][];
            for (int i = 0; i < HistoryLength; i++)
            {
                powerHistory[i] = new double[BinCount];
                spreadHistory[i] = new double[BinCount];
            }

            List<FrequencyPeak>[] bandPeaks = new List<FrequencyPeak>[4];
            for (int b = 0; b < 4; b++) bandPeaks[b] = new List<FrequencyPeak>();

            short[] sampleWindow = new short[FrameLength];
            double[] real = new double[FrameLength];
            double[] imag = new double[FrameLength];
            double[] currentSpread = new double[BinCount];

            int historyCount = 0;
            int totalSamples = samples16k.Length;

            for (int chunkStart = 0; chunkStart + HopLength <= totalSamples; chunkStart += HopLength)
            {
                Array.Copy(sampleWindow, HopLength, sampleWindow, 0, FrameLength - HopLength);
                Array.Copy(samples16k, chunkStart, sampleWindow, FrameLength - HopLength, HopLength);

                for (int i = 0; i < FrameLength; i++)
                {
                    real[i] = sampleWindow[i] * HannWindow[i];
                    imag[i] = 0.0;
                }

                FftRadix2(real, imag);

                double[] power = new double[BinCount];
                for (int k = 0; k < BinCount; k++)
                {
                    double p = (real[k] * real[k] + imag[k] * imag[k]) / 131072.0;
                    power[k] = p < 1e-10 ? 1e-10 : p;
                }

                Array.Copy(power, currentSpread, BinCount);
                for (int k = 0; k <= BinCount - 3; k++)
                {
                    double m = power[k];
                    if (power[k + 1] > m) m = power[k + 1];
                    if (power[k + 2] > m) m = power[k + 2];
                    currentSpread[k] = m;
                }

                historyCount++;

                for (int s = 0; s < SpreadBackLags.Length; s++)
                {
                    int earlierSlot = HistorySlot(historyCount, SpreadBackLags[s]);
                    double[] earlier = spreadHistory[earlierSlot];
                    for (int k = 0; k < BinCount; k++)
                    {
                        if (currentSpread[k] > earlier[k])
                        {
                            earlier[k] = currentSpread[k];
                        }
                    }
                }

                int currentSlot = HistorySlot(historyCount, 0);
                powerHistory[currentSlot] = power;
                double[] storedSpread = spreadHistory[currentSlot];
                Array.Copy(currentSpread, storedSpread, BinCount);

                if (historyCount > PeakLag)
                {
                    uint frameIndex = (uint)(historyCount - 1 - PeakLag);
                    double[] candidate = powerHistory[HistorySlot(historyCount, PeakLag)];
                    double[] reference = spreadHistory[HistorySlot(historyCount, ReferenceLag)];

                    double[][] timeNeighbours = new double[TimeNeighbourDistances.Length * 2][];
                    for (int t = 0; t < TimeNeighbourDistances.Length; t++)
                    {
                        int d = TimeNeighbourDistances[t];
                        timeNeighbours[t * 2] = spreadHistory[HistorySlot(historyCount, ReferenceLag - d)];
                        timeNeighbours[t * 2 + 1] = spreadHistory[HistorySlot(historyCount, ReferenceLag + d)];
                    }

                    for (int bin = FirstPeakBin; bin <= LastPeakBin; bin++)
                    {
                        double candidatePower = candidate[bin];
                        int below = bin - 1;

                        if (candidatePower < MinPeakPower || candidatePower < reference[below])
                        {
                            continue;
                        }

                        bool beatsFreq = true;
                        for (int f = 0; f < FrequencyNeighbourDistances.Length; f++)
                        {
                            int d = FrequencyNeighbourDistances[f];
                            if (candidatePower <= reference[below - d] || candidatePower <= reference[below + d])
                            {
                                beatsFreq = false;
                                break;
                            }
                        }
                        if (!beatsFreq) continue;

                        bool beatsTime = true;
                        for (int t = 0; t < timeNeighbours.Length; t++)
                        {
                            if (candidatePower <= timeNeighbours[t][below])
                            {
                                beatsTime = false;
                                break;
                            }
                        }
                        if (!beatsTime) continue;

                        double magnitude = LogMagnitude(candidatePower);
                        double belowMag = LogMagnitude(candidate[bin - 1]);
                        double aboveMag = LogMagnitude(candidate[bin + 1]);

                        double curvature = magnitude * 2.0 - belowMag - aboveMag;
                        if (curvature <= 0.0) continue;

                        double vertexOffset = (aboveMag - belowMag) * 32.0 / curvature;
                        int refinedBinInt = bin * 64 + (int)vertexOffset;
                        if (refinedBinInt <= 0 || refinedBinInt > ushort.MaxValue) continue;

                        ushort refinedBin = (ushort)refinedBinInt;
                        uint frequencyHz = (uint)refinedBin * RefinedBinHzNumerator / RefinedBinHzDenominator;

                        int band = -1;
                        if (frequencyHz >= 250 && frequencyHz <= 519) band = 0;
                        else if (frequencyHz >= 520 && frequencyHz <= 1449) band = 1;
                        else if (frequencyHz >= 1450 && frequencyHz <= 3499) band = 2;
                        else if (frequencyHz >= 3500 && frequencyHz <= 5500) band = 3;

                        if (band >= 0)
                        {
                            bandPeaks[band].Add(new FrequencyPeak
                            {
                                Frame = frameIndex,
                                Magnitude = (ushort)Math.Max(0, Math.Min(ushort.MaxValue, (int)magnitude)),
                                RefinedBin = refinedBin
                            });
                        }
                    }
                }
            }

            totalPeakCount = 0;
            for (int b = 0; b < 4; b++) totalPeakCount += bandPeaks[b].Count;

            using (var contentStream = new MemoryStream())
            using (var contentWriter = new BinaryWriter(contentStream))
            {
                for (int b = 0; b < 4; b++)
                {
                    List<FrequencyPeak> peaks = bandPeaks[b];
                    if (peaks.Count == 0) continue;

                    using (var bandStream = new MemoryStream())
                    using (var bandWriter = new BinaryWriter(bandStream))
                    {
                        uint prevFrame = 0;
                        for (int i = 0; i < peaks.Count; i++)
                        {
                            FrequencyPeak p = peaks[i];
                            uint delta = p.Frame - prevFrame;
                            if (delta >= 255u)
                            {
                                bandWriter.Write((byte)0xFF);
                                bandWriter.Write(p.Frame);
                                delta = 0;
                            }

                            bandWriter.Write((byte)delta);
                            bandWriter.Write(p.Magnitude);
                            bandWriter.Write(p.RefinedBin);
                            prevFrame = p.Frame;
                        }

                        byte[] bandBytes = bandStream.ToArray();
                        contentWriter.Write((uint)(0x60030040u + (uint)b));
                        contentWriter.Write((uint)bandBytes.Length);
                        contentWriter.Write(bandBytes);

                        int pad = (4 - (bandBytes.Length % 4)) % 4;
                        for (int p = 0; p < pad; p++) contentWriter.Write((byte)0);
                    }
                }

                byte[] innerPayload = contentStream.ToArray();
                uint bodyLength = (uint)(innerPayload.Length + 8);
                int totalSize = 48 + (int)bodyLength;
                byte[] full = new byte[totalSize];

                using (var ms = new MemoryStream(full))
                using (var w = new BinaryWriter(ms))
                {
                    // 48-byte Shazam header
                    w.Write(0xCAFE2580u);
                    w.Write(0u); // CRC32 placeholder
                    w.Write(bodyLength);
                    w.Write(0x94119C00u);
                    w.Write(0u);
                    w.Write(0u);
                    w.Write(0u);
                    w.Write((uint)(3u << 27)); // 16000 Hz sample rate ID
                    w.Write(0u);
                    w.Write(0u);
                    w.Write((uint)(totalSamples + 3840));
                    w.Write(0x007C0000u);

                    // Outer TLV container
                    w.Write(0x40000000u);
                    w.Write(bodyLength);
                    w.Write(innerPayload);
                }

                uint crc = ComputeCrc32(full, 8, full.Length - 8);
                byte[] crcBytes = BitConverter.GetBytes(crc);
                Buffer.BlockCopy(crcBytes, 0, full, 4, 4);

                return full;
            }
        }

        private static void FftRadix2(double[] real, double[] imag)
        {
            int n = real.Length;
            int j = 0;
            for (int i = 1; i < n; i++)
            {
                int bit = n >> 1;
                while ((j & bit) != 0)
                {
                    j ^= bit;
                    bit >>= 1;
                }
                j ^= bit;

                if (i < j)
                {
                    double tr = real[i];
                    real[i] = real[j];
                    real[j] = tr;

                    double ti = imag[i];
                    imag[i] = imag[j];
                    imag[j] = ti;
                }
            }

            for (int len = 2; len <= n; len <<= 1)
            {
                double ang = -2.0 * Math.PI / len;
                double wLenReal = Math.Cos(ang);
                double wLenImag = Math.Sin(ang);

                for (int i = 0; i < n; i += len)
                {
                    double wReal = 1.0;
                    double wImag = 0.0;
                    int half = len >> 1;

                    for (int k = 0; k < half; k++)
                    {
                        int even = i + k;
                        int odd = i + k + half;

                        double uReal = real[even];
                        double uImag = imag[even];
                        double tReal = real[odd] * wReal - imag[odd] * wImag;
                        double tImag = real[odd] * wImag + imag[odd] * wReal;

                        real[even] = uReal + tReal;
                        imag[even] = uImag + tImag;
                        real[odd] = uReal - tReal;
                        imag[odd] = uImag - tImag;

                        double nextWReal = wReal * wLenReal - wImag * wLenImag;
                        wImag = wReal * wLenImag + wImag * wLenReal;
                        wReal = nextWReal;
                    }
                }
            }
        }
    }
}
