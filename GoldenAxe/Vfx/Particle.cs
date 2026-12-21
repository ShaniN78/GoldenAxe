namespace GoldenAxe;

internal enum ParticleKind : byte
{
    Spark,
    Dust,
    Ember,
    Magic,
    Trail,
    Sparkle,
    Mote
}

internal struct Particle
{
    public float X, Y;
    public float Vx, Vy;
    public float Life, MaxLife;
    public float Size;
    public byte R, G, B;
    public ParticleKind Kind;
    public bool Additive;
    public bool Alive;
}
