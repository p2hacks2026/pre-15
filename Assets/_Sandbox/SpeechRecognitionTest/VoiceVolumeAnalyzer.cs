using System;
using UnityEngine;

namespace P2Hacks.Sandbox.SpeechRecognition
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(MicrophoneCapture))]
    public sealed class VoiceVolumeAnalyzer : MonoBehaviour
    {
        private const float SilenceFloorDb = -80f;
        private const float MeterMinDb = -60f;

        [SerializeField] private bool _showMeter = true;

        private MicrophoneCapture _capture;

        public float Rms { get; private set; }
        public float Peak { get; private set; }
        public float RmsDbfs { get; private set; } = SilenceFloorDb;
        public float PeakDbfs { get; private set; } = SilenceFloorDb;

        private void OnEnable()
        {
            _capture = GetComponent<MicrophoneCapture>();
            _capture.SamplesCaptured += OnSamplesCaptured;
            ResetMeter();
        }

        private void OnDisable()
        {
            if (_capture != null)
            {
                _capture.SamplesCaptured -= OnSamplesCaptured;
            }
            ResetMeter();
        }

        private void Update()
        {
            if (_capture == null || !_capture.IsCapturing)
            {
                ResetMeter();
            }
        }

        private void OnSamplesCaptured(float[] samples, int sampleRate, int channels, long firstFrameIndex)
        {
            // 約20ms分の全チャンネルを対象に音量を計算する。
            Analyze(samples, out float rms, out float peak);
            Rms = rms;
            Peak = peak;
            RmsDbfs = AmplitudeToDbfs(rms);
            PeakDbfs = AmplitudeToDbfs(peak);
        }

        public static void Analyze(float[] samples, out float rms, out float peak)
        {
            rms = 0f;
            peak = 0f;
            if (samples == null || samples.Length == 0)
            {
                return;
            }

            double sumSquares = 0.0;
            foreach (float sample in samples)
            {
                float magnitude = Mathf.Abs(sample);
                sumSquares += (double)sample * sample;
                peak = Mathf.Max(peak, magnitude);
            }
            rms = (float)Math.Sqrt(sumSquares / samples.Length);
        }

        public static float AmplitudeToDbfs(float amplitude)
        {
            // デジタル波形の相対値であり、物理的な音圧(dB SPL)ではない。
            if (amplitude <= 0f)
            {
                return SilenceFloorDb;
            }
            return Mathf.Clamp(20f * Mathf.Log10(amplitude), SilenceFloorDb, 0f);
        }

        private void ResetMeter()
        {
            Rms = 0f;
            Peak = 0f;
            RmsDbfs = SilenceFloorDb;
            PeakDbfs = SilenceFloorDb;
        }

        private void OnGUI()
        {
            if (!_showMeter || _capture == null || Event.current.type != EventType.Repaint)
            {
                return;
            }

            // 検証用のためCanvasを必要としない簡易メーターにする。
            float width = Mathf.Min(520f, Screen.width - 24f);
            if (width < 100f)
            {
                return;
            }

            GUI.Box(new Rect(12f, 12f, width, 164f), "Microphone Volume Test");
            GUI.Label(new Rect(24f, 38f, width - 24f, 20f), "Device: " + _capture.DeviceName);
            GUI.Label(new Rect(24f, 58f, width - 24f, 20f),
                $"Status: {_capture.Status} / {_capture.SampleRate} Hz / {_capture.Channels} ch");
            GUI.Label(new Rect(24f, 80f, width - 24f, 20f),
                $"RMS: {Rms:F4} ({RmsDbfs:F1} dBFS)   Peak: {Peak:F4} ({PeakDbfs:F1} dBFS)");

            float meterWidth = width - 24f;
            float level = Mathf.InverseLerp(MeterMinDb, 0f, RmsDbfs);
            Color previousColor = GUI.color;
            GUI.color = new Color(0.15f, 0.15f, 0.15f);
            GUI.DrawTexture(new Rect(24f, 107f, meterWidth, 22f), Texture2D.whiteTexture);
            if (level > 0f)
            {
                GUI.color = new Color(0.20f, 0.75f, 0.35f);
                GUI.DrawTexture(new Rect(24f, 107f, meterWidth * level, 22f), Texture2D.whiteTexture);
            }
            GUI.color = previousColor;

            GUI.Label(new Rect(24f, 132f, meterWidth, 20f), "-60 dBFS");
            GUI.Label(new Rect(24f + meterWidth - 60f, 132f, 60f, 20f), "0 dBFS");
        }
    }
}
