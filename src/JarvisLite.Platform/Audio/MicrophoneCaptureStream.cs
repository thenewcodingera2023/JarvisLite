using System.IO;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace JarvisLite.Platform.Audio;

/// <summary>Resolves an MMDevice by id without leaking NAudio into the Core abstraction.</summary>
internal static class MmDevices
{
    // Kept alive for the process: disposing the enumerator can invalidate the COM context of the
    // MMDevice it returned (which then fails to activate an audio client).
    private static readonly MMDeviceEnumerator Enumerator = new();

    public static MMDevice? GetById(string id)
    {
        try
        {
            return Enumerator.GetDevice(id);
        }
        catch
        {
            return null;
        }
    }
}

/// <summary>
/// Captures from a specific WASAPI input device and exposes a blocking 16 kHz / 16-bit / mono PCM stream
/// for <c>SpeechRecognitionEngine.SetInputToAudioStream</c>. Read() blocks until real audio is available,
/// so the recognizer is throttled to real time and never fed injected silence (which would corrupt timing).
/// </summary>
public sealed class MicrophoneCaptureStream : Stream
{
    public const int TargetSampleRate = 16000;

    private readonly MMDevice _device;
    private readonly WasapiCapture _capture;
    private readonly BufferedWaveProvider _buffer;
    private readonly IWaveProvider _pcm16;
    private readonly AutoResetEvent _dataReady = new(false);
    private readonly object _readLock = new();

    private volatile bool _stopped;
    private long _position;

    public MicrophoneCaptureStream(MMDevice device)
    {
        _device = device;
        _capture = new WasapiCapture(device);

        var sourceFormat = _capture.WaveFormat;
        _buffer = new BufferedWaveProvider(sourceFormat)
        {
            BufferDuration = TimeSpan.FromSeconds(5),
            DiscardOnBufferOverflow = true,
            ReadFully = false,
        };

        ISampleProvider samples = _buffer.ToSampleProvider();
        if (samples.WaveFormat.Channels != 1)
        {
            samples = new DownmixToMonoSampleProvider(samples);
        }

        if (samples.WaveFormat.SampleRate != TargetSampleRate)
        {
            samples = new WdlResamplingSampleProvider(samples, TargetSampleRate);
        }

        _pcm16 = new SampleToWaveProvider16(samples);

        _capture.DataAvailable += OnDataAvailable;
        _capture.RecordingStopped += (_, _) =>
        {
            _stopped = true;

            // NAudio raises RecordingStopped asynchronously, which can land AFTER Dispose() has already
            // disposed _dataReady — touching it then would throw on the teardown path. Guard defensively.
            try
            {
                _dataReady.Set();
            }
            catch (ObjectDisposedException)
            {
                // The reader is already gone; nothing to signal.
            }
        };
    }

    public WaveFormat OutputFormat => _pcm16.WaveFormat; // 16 kHz / 16-bit / mono

    public event EventHandler<float>? LevelChanged;

    /// <summary>Begin capturing. Throws if the device's capture endpoint can't be opened.</summary>
    public void Start() => _capture.StartRecording();

    private void OnDataAvailable(object? sender, WaveInEventArgs e)
    {
        _buffer.AddSamples(e.Buffer, 0, e.BytesRecorded);
        RaiseLevel(e.Buffer, e.BytesRecorded);
        _dataReady.Set();
    }

    private void RaiseLevel(byte[] buffer, int bytes)
    {
        if (LevelChanged is null)
        {
            return;
        }

        var format = _capture.WaveFormat;
        var peak = 0f;

        if (format.BitsPerSample == 32)
        {
            for (var i = 0; i + 4 <= bytes; i += 4)
            {
                var abs = Math.Abs(BitConverter.ToSingle(buffer, i));
                if (abs > peak)
                {
                    peak = abs;
                }
            }
        }
        else if (format.BitsPerSample == 16)
        {
            for (var i = 0; i + 2 <= bytes; i += 2)
            {
                var abs = Math.Abs(BitConverter.ToInt16(buffer, i) / 32768f);
                if (abs > peak)
                {
                    peak = abs;
                }
            }
        }

        LevelChanged?.Invoke(this, Math.Min(peak, 1f));
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        lock (_readLock)
        {
            while (!_stopped)
            {
                var read = _pcm16.Read(buffer, offset, count);
                if (read > 0)
                {
                    _position += read;
                    return read;
                }

                _dataReady.WaitOne(200);
            }

            // Drain whatever remains so the recognizer ends cleanly.
            var drained = _pcm16.Read(buffer, offset, count);
            _position += drained;
            return drained;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _stopped = true;
            _dataReady.Set();

            try
            {
                _capture.DataAvailable -= OnDataAvailable;
                _capture.StopRecording();
                _capture.Dispose();
            }
            catch
            {
                // ignore
            }

            try
            {
                _device.Dispose();
            }
            catch
            {
                // ignore
            }

            _dataReady.Dispose();
        }

        base.Dispose(disposing);
    }

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    // SAPI's SetInputToAudioStream probes Length/Position/Seek. These must not throw (a thrown
    // NotSupportedException there is what aborts capture); report the running byte position instead.
    public override long Length => _position;

    public override long Position
    {
        get => _position;
        set { /* live stream: ignore seeks */ }
    }

    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin) => _position;

    public override void SetLength(long value)
    {
        // live stream: ignore
    }

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}

/// <summary>Averages all channels to mono. Handles any channel count (stereo, mic arrays, etc.).</summary>
internal sealed class DownmixToMonoSampleProvider : ISampleProvider
{
    private readonly ISampleProvider _source;
    private readonly int _channels;
    private float[] _scratch = Array.Empty<float>();

    public DownmixToMonoSampleProvider(ISampleProvider source)
    {
        _source = source;
        _channels = source.WaveFormat.Channels;
        WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(source.WaveFormat.SampleRate, 1);
    }

    public WaveFormat WaveFormat { get; }

    public int Read(float[] buffer, int offset, int count)
    {
        var needed = count * _channels;
        if (_scratch.Length < needed)
        {
            _scratch = new float[needed];
        }

        var read = _source.Read(_scratch, 0, needed);
        var frames = read / _channels;

        for (var frame = 0; frame < frames; frame++)
        {
            var sum = 0f;
            for (var c = 0; c < _channels; c++)
            {
                sum += _scratch[(frame * _channels) + c];
            }

            buffer[offset + frame] = sum / _channels;
        }

        return frames;
    }
}
