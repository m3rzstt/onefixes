using System.IO;
using System.Media;
using System.Text;

namespace Onefixes;

/// <summary>Короткий звук нажатия кнопки. Генерируется в памяти — отдельных файлов не нужно.</summary>
public static class Sfx
{
    static SoundPlayer _click;
    static long _lastTick;
    public static bool Enabled = true;

    public static void Init()
    {
        try { _click = Make(1500, 750, 0.045, 0.30); }
        catch { _click = null; }
    }

    public static void Click()
    {
        if (!Enabled || _click == null) return;
        // не чаще раза в 30 мс, чтобы быстрые клики не сливались в треск
        long now = Environment.TickCount64;
        if (now - _lastTick < 30) return;
        _lastTick = now;
        try { _click.Play(); } catch { }
    }

    /// <summary>Два тона (основной и октавой ниже) с мгновенной атакой и быстрым затуханием: мягкий «тик».</summary>
    static SoundPlayer Make(double f1, double f2, double seconds, double amp)
    {
        const int rate = 44100;
        int n = (int)(rate * seconds);
        var ms = new MemoryStream();
        var w = new BinaryWriter(ms, Encoding.ASCII, true);
        w.Write(Encoding.ASCII.GetBytes("RIFF"));
        w.Write(36 + n * 2);
        w.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
        w.Write(16);
        w.Write((short)1);       // PCM
        w.Write((short)1);       // моно
        w.Write(rate);
        w.Write(rate * 2);
        w.Write((short)2);
        w.Write((short)16);
        w.Write(Encoding.ASCII.GetBytes("data"));
        w.Write(n * 2);
        for (int i = 0; i < n; i++)
        {
            double t = i / (double)rate;
            double env = Math.Exp(-t * 85) * Math.Min(1.0, t / 0.0012);
            double v = (Math.Sin(2 * Math.PI * f1 * t) * 0.65 + Math.Sin(2 * Math.PI * f2 * t) * 0.35) * env * amp;
            w.Write((short)(v * short.MaxValue));
        }
        w.Flush();
        ms.Position = 0;
        var p = new SoundPlayer(ms);
        p.Load();
        return p;
    }
}
