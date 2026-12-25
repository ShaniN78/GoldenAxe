using System;

namespace GoldenAxe;

/// <summary>Fixed particle pool. Spawn, update and compact never allocate.</summary>
internal sealed class ParticlePool
{
    public const int DefaultCapacity = 1024;

    private readonly Particle[] m_items;
    private int m_live;

    public ParticlePool(int capacity = DefaultCapacity)
    {
        if (capacity < 8)
            throw new ArgumentOutOfRangeException(nameof(capacity));
        m_items = new Particle[capacity];
    }

    public int Capacity => m_items.Length;

    public int LiveCount => m_live;

    public ReadOnlySpan<Particle> Live => m_items.AsSpan(0, m_live);

    public void Clear()
    {
        Array.Clear(m_items);
        m_live = 0;
    }

    public void Scroll(float dx, float dy)
    {
        if (dx == 0 && dy == 0)
            return;
        for (var i = 0; i < m_live; i++)
        {
            m_items[i].X += dx;
            m_items[i].Y += dy;
        }
    }

    public bool TrySpawn(in Particle particle)
    {
        if (m_live >= m_items.Length)
            return false;
        var slot = particle;
        slot.Alive = true;
        if (slot.MaxLife <= 0f)
            slot.MaxLife = Math.Max(slot.Life, 0.05f);
        if (slot.Life <= 0f)
            slot.Life = slot.MaxLife;
        m_items[m_live++] = slot;
        return true;
    }

    public void Update(float dt)
    {
        if (dt <= 0f)
            dt = 1f / 60f;
        var write = 0;
        for (var i = 0; i < m_live; i++)
        {
            ref var p = ref m_items[i];
            if (!p.Alive)
                continue;
            p.Life -= dt;
            if (p.Life <= 0f)
            {
                p.Alive = false;
                continue;
            }
            p.X += p.Vx * dt;
            p.Y += p.Vy * dt;
            switch (p.Kind)
            {
                case ParticleKind.Dust:
                    p.Vy += 18f * dt;
                    p.Vx *= 1f - 1.4f * dt;
                    break;
                case ParticleKind.Ember:
                case ParticleKind.Magic:
                    p.Vy -= 12f * dt;
                    p.Vx += MathF.Sin((p.MaxLife - p.Life) * 9f + p.X * 0.01f) * 8f * dt;
                    break;
                case ParticleKind.Spark:
                    p.Vy += 90f * dt;
                    p.Vx *= 1f - 0.8f * dt;
                    break;
                case ParticleKind.Trail:
                    p.Vx *= 1f - 2.2f * dt;
                    p.Vy *= 1f - 2.2f * dt;
                    break;
                case ParticleKind.Sparkle:
                    p.Vy -= 22f * dt;
                    break;
                default:
                    p.Vx += MathF.Sin(p.Y * 0.02f + p.Life * 3f) * 4f * dt;
                    break;
            }
            m_items[write++] = p;
        }
        if (write < m_live)
            Array.Clear(m_items, write, m_live - write);
        m_live = write;
    }
}
