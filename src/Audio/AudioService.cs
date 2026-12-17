using System;
using System.Collections.Generic;
using Godot;

namespace PurrKitchen.Audio
{
    /// <summary>
    /// Procedurally synthesized UI sounds (no external audio assets needed,
    /// tiny APK, CC0-clean). Pleasant sine/triangle blips: click, pop,
    /// success arpeggio, gentle fail, and a soft meow-ish chirp.
    /// Swap point: replace Synth() bodies with AudioStream resources later.
    /// </summary>
    public partial class AudioService : Node
    {
        public Func<bool> SoundEnabled = () => true;
        private readonly List<AudioStreamPlayer> _pool = new List<AudioStreamPlayer>();
        private readonly Dictionary<string, AudioStreamWav> _cache = new Dictionary<string, AudioStreamWav>();
        private const int Rate = 22050;

        public override void _Ready()
        {
            for (int i = 0; i < 4; i++)
            {
                var p = new AudioStreamPlayer();
                p.Bus = "Master";
                AddChild(p);
                _pool.Add(p);
            }
        }

        private AudioStreamWav Synth(string name, double[] freqs, double noteSec, double slideTo = 0)
        {
            if (_cache.TryGetValue(name, out var cached)) return cached;
            int total = (int)(Rate * noteSec * freqs.Length);
            var data = new byte[total * 2];
            for (int i = 0; i < total; i++)
            {
                double t = i / (double)Rate;
                int note = Math.Min(freqs.Length - 1, (int)(t / noteSec));
                double f = freqs[note];
                if (slideTo > 0) f = f + (slideTo - f) * (t / (noteSec * freqs.Length));
                double env = Math.Min(1.0, t * 40) * Math.Pow(1.0 - t / (noteSec * freqs.Length), 0.6);
                double s = Math.Sin(2 * Math.PI * f * t) * 0.5 + Math.Sin(4 * Math.PI * f * t) * 0.15;
                short v = (short)(s * env * 16000);
                data[i * 2] = (byte)(v & 0xFF); data[i * 2 + 1] = (byte)((v >> 8) & 0xFF);
            }
            var wav = new AudioStreamWav
            {
                Format = AudioStreamWav.FormatEnum.Format16Bits,
                MixRate = Rate, Stereo = false, Data = data
            };
            _cache[name] = wav;
            return wav;
        }

        private void Play(AudioStreamWav wav, double volumeDb = -6)
        {
            if (!SoundEnabled()) return;
            foreach (var p in _pool)
            {
                if (!p.Playing) { p.Stream = wav; p.VolumeDb = (float)volumeDb; p.Play(); return; }
            }
        }

        public void Click() => Play(Synth("click", new[] { 880.0 }, 0.07));
        public void Pop() => Play(Synth("pop", new[] { 440.0, 660.0 }, 0.06));
        public void Success() => Play(Synth("success", new[] { 523.25, 659.25, 783.99, 1046.5 }, 0.12));
        public void Fail() => Play(Synth("fail", new[] { 392.0, 329.63, 261.63 }, 0.18));
        public void Meow() => Play(Synth("meow", new[] { 700.0 }, 0.35, 520));

        /// <summary>Soft ambient purr loop while cooking: low triangle hum, looped by player restart in UI layer if desired.</summary>
        public void PurrStart() => Play(Synth("purr", new[] { 55.0 }, 1.0), -18);
    }
}
