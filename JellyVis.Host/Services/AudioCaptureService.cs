using System;
using System.Collections.Generic;
using System.Linq;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Dsp;

namespace JellyVis.Host.Services;

public class AudioDataPacket
{
    public double  Rms  { get; }
    public float[] Fft  { get; }
    public float[] Wave { get; } // time-domain waveform for Butterchurn

    public AudioDataPacket(double rms, float[] fft, float[] wave)
    {
        Rms  = rms;
        Fft  = fft;
        Wave = wave;
    }
}

public sealed class AudioCaptureService : IDisposable
{
    private static readonly Lazy<AudioCaptureService> _instance = new(() => new AudioCaptureService());
    public static AudioCaptureService Instance => _instance.Value;

    public event Action<AudioDataPacket>? AudioFrameAvailable;

    private WasapiLoopbackCapture? _capture;
    private readonly int     _fftSize = 1024;
    private readonly Complex[] _fftBuffer;
    private readonly float[]   _fftBins;
    private readonly List<byte> _byteBuffer = new();

    private AudioCaptureService()
    {
        _fftBuffer = new Complex[_fftSize];
        _fftBins   = new float[_fftSize / 2];
        Start();
    }

    public void Start()
    {
        if (_capture != null) return;
        _capture = new WasapiLoopbackCapture();
        _capture.DataAvailable    += OnDataAvailable;
        _capture.RecordingStopped += (s, e) => Stop();
        _capture.StartRecording();
    }

    private void OnDataAvailable(object? sender, WaveInEventArgs e)
    {
        if (e.BytesRecorded <= 0) return;
        _byteBuffer.AddRange(e.Buffer.Take(e.BytesRecorded));

        while (_byteBuffer.Count >= _fftSize * 4)
        {
            float[] pcm = new float[_fftSize];
            byte[] raw = _byteBuffer.ToArray();
            for (int i = 0; i < _fftSize; i++)
                pcm[i] = BitConverter.ToSingle(raw, i * 4);
            _byteBuffer.RemoveRange(0, _fftSize * 4);

            double rms = ComputeRms(pcm);
            ComputeFft(pcm);

            float[] fftCopy  = new float[_fftBins.Length];
            Array.Copy(_fftBins, fftCopy, _fftBins.Length);

            // Build normalised waveform array (0.0-1.0, centred at 0.5)
            float[] wave = new float[_fftSize];
            for (int i = 0; i < _fftSize; i++)
                wave[i] = Math.Clamp(pcm[i] * 0.5f + 0.5f, 0f, 1f);

            AudioFrameAvailable?.Invoke(new AudioDataPacket(rms, fftCopy, wave));
        }
    }

    private double ComputeRms(float[] pcm)
    {
        double sum = 0;
        foreach (var s in pcm) sum += s * s;
        return Math.Sqrt(sum / pcm.Length);
    }

    private void ComputeFft(float[] pcm)
    {
        for (int i = 0; i < _fftSize; i++)
        {
            float w = (float)(0.5 * (1 - Math.Cos(2 * Math.PI * i / (_fftSize - 1))));
            _fftBuffer[i].X = pcm[i] * w;
            _fftBuffer[i].Y = 0;
        }
        int m = (int)Math.Log2(_fftSize);
        FastFourierTransform.FFT(true, m, _fftBuffer);

        // Compute raw magnitudes, find peak for normalization
        float currentMax = 0.001f;
        for (int i = 0; i < _fftBins.Length; i++)
        {
            float mag = (float)Math.Sqrt(
                _fftBuffer[i].X * _fftBuffer[i].X +
                _fftBuffer[i].Y * _fftBuffer[i].Y);
            _fftBins[i] = mag;
            if (mag > currentMax) currentMax = mag;
        }

        // Normalize to current frame peak — JS handles dynamic range scaling
        for (int i = 0; i < _fftBins.Length; i++)
            _fftBins[i] = Math.Clamp(_fftBins[i] / currentMax, 0f, 1f);
    }

    public void Stop()
    {
        _capture?.StopRecording();
        _capture?.Dispose();
        _capture = null;
    }

    public void Dispose() => Stop();
}
