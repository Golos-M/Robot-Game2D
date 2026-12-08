using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Numerics;
using System.Windows.Forms;

namespace RobotGame2D;

// Визуальные эффекты не участвуют в проверке столкновений.
sealed class Spark
{
    public Vector2 Position, Velocity;
    public float Life, Duration, Size;
    public Color Color;
}
sealed class ShockRing
{
    public Vector2 Position;
    public float Life, Duration, Radius;
    public Color Color;
}
sealed class CombatText
{
    public Vector2 Position;
    public float Life;
    public string Text = "";
    public Color Color;
}

public partial class GameForm
{
    private readonly List<Spark> sparks = new();
    private readonly List<ShockRing> rings = new();
    private readonly List<CombatText> combatTexts = new();
    private readonly Random fxRandom = new();
    private Vector2 dashDirection, playerKick, shakeOffset;
    private float recoil, bloom, muzzleTime, shakePower, damageFlash, hitMarker;
    private float dashTime, dashCooldown, pulseCooldown, overdriveTime, energy;
    private float comboTimer, reloadDuration = 1;
    private int combo, criticalLevel, dashLevel;
    private bool effectsEnabled = true;
    private float DashRecharge => 2.8f - .3f * dashLevel;
    private const float PulseRecharge = 9;

    private void ResetAction()
    {
        criticalLevel = dashLevel = 0;
        energy = 0;
        ClearActionWave();
    }

    private void ClearActionWave()
    {
        sparks.Clear(); rings.Clear(); combatTexts.Clear();
        playerKick = shakeOffset = dashDirection = Vector2.Zero;
        recoil = bloom = muzzleTime = shakePower = damageFlash = hitMarker = 0;
        dashTime = dashCooldown = pulseCooldown = overdriveTime = comboTimer = 0;
        combo = 0;
    }

    private void StartDash()
    {
        if (dashCooldown > 0) return;
        Vector2 direction = Vector2.Zero;
        if (keys.Contains(Keys.W) || keys.Contains(Keys.Up)) direction.Y--;
        if (keys.Contains(Keys.S) || keys.Contains(Keys.Down)) direction.Y++;
        if (keys.Contains(Keys.A) || keys.Contains(Keys.Left)) direction.X--;
        if (keys.Contains(Keys.D) || keys.Contains(Keys.Right)) direction.X++;
        dashDirection = direction == Vector2.Zero ? aim : Unit(direction);
        dashTime = .16f;
        dashCooldown = DashRecharge;
        playerKick = Vector2.Zero;
        Ring(player, Color.DeepSkyBlue, 60, .26f);
        Shake(4);
    }

    private void UsePulse()
    {
        if (pulseCooldown > 0) return;
        pulseCooldown = PulseRecharge;
        int removed = enemyBullets.RemoveAll(p => Vector2.DistanceSquared(p.Position, player) <= 165 * 165);
        energy = Math.Min(100, energy + removed * 1.5f);
        Explode(player, 165, 55 + damageLevel * 8, null);
        Ring(player, Color.DeepSkyBlue, 165, .5f);
        Notify("ИМПУЛЬС: снаряды уничтожены");
    }

    private void UseOverdrive()
    {
        if (energy < 100 || overdriveTime > 0) return;
        energy = 0;
        overdriveTime = 7;
        Ring(player, Color.Gold, 100, .55f);
        Notify("OVERDRIVE: ускорение и повышенный урон");
    }

    private void UpdateAction(float dt)
    {
        hitMarker = Math.Max(0, hitMarker - dt);
        dashCooldown = Math.Max(0, dashCooldown - dt);
        pulseCooldown = Math.Max(0, pulseCooldown - dt);
        overdriveTime = Math.Max(0, overdriveTime - dt);
        comboTimer = Math.Max(0, comboTimer - dt);
        if (comboTimer == 0) combo = 0;
        recoil *= MathF.Exp(-12 * dt);
        bloom *= MathF.Exp(-5 * dt);
        playerKick *= MathF.Exp(-12 * dt);
        muzzleTime = Math.Max(0, muzzleTime - dt);
        damageFlash = Math.Max(0, damageFlash - dt);
        shakePower *= MathF.Exp(-13 * dt);
        shakeOffset = effectsEnabled && shakePower > .15f
            ? new Vector2((float)(fxRandom.NextDouble() * 2 - 1), (float)(fxRandom.NextDouble() * 2 - 1)) * shakePower
            : Vector2.Zero;
        for (int i = sparks.Count - 1; i >= 0; i--)
        {
            Spark p = sparks[i]; p.Life -= dt;
            if (p.Life <= 0) { sparks.RemoveAt(i); continue; }
            p.Position += p.Velocity * dt;
            p.Velocity *= MathF.Exp(-4 * dt);
        }
        for (int i = rings.Count - 1; i >= 0; i--)
        {
            rings[i].Life -= dt;
            if (rings[i].Life <= 0) rings.RemoveAt(i);
        }
        for (int i = combatTexts.Count - 1; i >= 0; i--)
        {
            CombatText t = combatTexts[i]; t.Life -= dt;
            if (t.Life <= 0) { combatTexts.RemoveAt(i); continue; }
            t.Position -= new Vector2(0, 38 * dt);
        }
    }

    private void DamageEnemy(Enemy en, int damage, Vector2 direction, bool critical)
    {
        en.Health -= damage;
        en.Flash = .075f;
        en.Knockback += direction * (en.Type == EnemyType.Boss ? 35 : en.Type == EnemyType.Tank ? 85 : 185);
        if (en.Knockback.LengthSquared() > 350 * 350) en.Knockback = Unit(en.Knockback) * 350;
        Burst(en.Position, critical ? Color.Gold : Color.Orange, critical ? 12 : 5, 65, 220, .35f);
        FloatText(en.Position - new Vector2(0, en.Radius + 10), critical ? $"{damage}!" : damage.ToString(), critical ? Color.Gold : Color.White);
        if (en.Health > 0) return;
        if (!enemies.Remove(en)) return;
        if (en.Type == EnemyType.Boss) boss = null;
        else killedThisWave++;
        score += en.Reward;
        combo++;
        comboTimer = 3.5f;
        int bonus = (int)(en.Reward * Math.Min(.5f, (combo - 1) * .1f));
        credits += en.Reward + bonus;
        energy = Math.Min(100, energy + (en.Type == EnemyType.Boss ? 50 : 14));
        Burst(en.Position, Color.OrangeRed, en.Type == EnemyType.Boss ? 80 : 24, 55, 330, .7f);
        Ring(en.Position, Color.Orange, en.Radius * 3, .45f);
        Shake(en.Type == EnemyType.Boss ? 16 : 4);
        if (bonus > 0) FloatText(en.Position, $"+{bonus} CR", Color.SpringGreen);
        if (en.Type == EnemyType.Boss)
        {
            DropItem(en.Position, ItemType.Medkit);
            DropItem(en.Position + new Vector2(28, 0), ItemType.Armor);
            DropItem(en.Position + new Vector2(-28, 0), ItemType.Ammo);
            Notify("БОСС УНИЧТОЖЕН");
        }
        else if (rnd.NextDouble() < .13) DropItem(en.Position, ItemType.Ammo);
        else if (rnd.NextDouble() < .08) DropItem(en.Position, ItemType.Medkit);
    }

    private void Explode(Vector2 position, float radius, int damage, Enemy? exclude)
    {
        Ring(position, Color.Gold, radius, .38f);
        Burst(position, Color.Orange, 38, 90, 350, .55f);
        Shake(8);
        // Обратный обход: уничтожение противника удаляет его из списка.
        for (int i = enemies.Count - 1; i >= 0; i--)
        {
            Enemy en = enemies[i];
            if (ReferenceEquals(en, exclude)) continue;
            Vector2 delta = en.Position - position;
            float dist = delta.Length();
            if (dist > radius + en.Radius) continue;
            int dealt = Math.Max(1, (int)(damage * (1 - .5f * Math.Min(1, dist / radius))));
            DamageEnemy(en, dealt, Unit(delta), false);
        }
    }

    private void Shake(float strength)
    {
        if (effectsEnabled) shakePower = Math.Max(shakePower, strength);
    }
    private void Burst(Vector2 position, Color color, int count, float minSpeed, float maxSpeed, float duration)
    {
        if (!effectsEnabled) return;
        for (int i = 0; i < count && sparks.Count < 750; i++)
        {
            float a = (float)fxRandom.NextDouble() * MathF.Tau;
            float speed = minSpeed + (float)fxRandom.NextDouble() * (maxSpeed - minSpeed);
            float life = duration * (.45f + (float)fxRandom.NextDouble() * .55f);
            sparks.Add(new Spark { Position = position, Velocity = new Vector2(MathF.Cos(a), MathF.Sin(a)) * speed, Color = color, Life = life, Duration = life, Size = 1.5f + (float)fxRandom.NextDouble() * 3 });
        }
    }
    private void Ring(Vector2 position, Color color, float radius, float duration)
    {
        if (rings.Count < 60) rings.Add(new ShockRing { Position = position, Color = color, Radius = radius, Life = duration, Duration = duration });
    }
    private void FloatText(Vector2 p, string text, Color color)
    {
        if (effectsEnabled && combatTexts.Count < 100) combatTexts.Add(new CombatText { Position = p, Text = text, Color = color, Life = .8f });
    }

    private void DrawActionBackground(Graphics g)
    {
        DrawBossWarning(g);
        foreach (ShockRing r in rings)
        {
            float t = Math.Clamp(r.Life / r.Duration, 0, 1);
            float radius = Math.Max(1, r.Radius * (1 - t));
            using Pen pen = new Pen(Color.FromArgb((int)(210 * t), r.Color), 2 + t * 3);
            g.DrawEllipse(pen, r.Position.X - radius, r.Position.Y - radius, radius * 2, radius * 2);
        }
        if (overdriveTime > 0 || dashTime > 0)
        {
            using Pen aura = new Pen(overdriveTime > 0 ? Color.Gold : Color.DeepSkyBlue, 3);
            g.DrawEllipse(aura, player.X - 30, player.Y - 30, 60, 60);
        }
    }

    private void DrawActionForeground(Graphics g)
    {
        if (!effectsEnabled) return;
        foreach (Spark p in sparks)
        {
            float t = Math.Clamp(p.Life / p.Duration, 0, 1);
            using SolidBrush brush = new SolidBrush(Color.FromArgb((int)(240 * t), p.Color));
            Circle(g, brush, p.Position, p.Size * (.4f + .6f * t));
        }
        using Font font = new Font("Segoe UI", 11, FontStyle.Bold);
        foreach (CombatText t in combatTexts)
        {
            using SolidBrush brush = new SolidBrush(Color.FromArgb((int)(255 * Math.Min(1, t.Life / .4f)), t.Color));
            g.DrawString(t.Text, font, brush, t.Position.X - 12, t.Position.Y);
        }
    }

    private void DrawActionHud(Graphics g)
    {
        using Font font = new Font("Segoe UI", 9, FontStyle.Bold);
        if (effectsEnabled && damageFlash > 0)
        {
            using SolidBrush flash = new SolidBrush(Color.FromArgb((int)(damageFlash / .24f * 65), Color.Red));
            g.FillRectangle(flash, 0, HudHeight, ClientSize.Width, ViewHeight);
        }
        // Панель поверх игрового мира; HUD и магазин не трясутся.
        int y = ClientSize.Height - 54;
        using SolidBrush panel = new SolidBrush(Color.FromArgb(225, 15, 19, 26));
        g.FillRectangle(panel, 0, y, ClientSize.Width, 54);
        g.DrawString(dashCooldown > 0 ? $"SPACE: Рывок {dashCooldown:0.0}с" : "SPACE: Рывок ГОТОВ", font, Brushes.DeepSkyBlue, 14, y + 5);
        Bar(g, 14, y + 25, 180, 6, 1 - dashCooldown / DashRecharge, Brushes.DeepSkyBlue);
        g.DrawString(pulseCooldown > 0 ? $"Q: Импульс {pulseCooldown:0.0}с" : "Q: Импульс ГОТОВ", font, Brushes.MediumPurple, 214, y + 5);
        Bar(g, 214, y + 25, 180, 6, 1 - pulseCooldown / PulseRecharge, Brushes.MediumPurple);
        g.DrawString(overdriveTime > 0 ? $"OVERDRIVE {overdriveTime:0.0}с" : $"F: Overdrive {energy:0}%", font, Brushes.Gold, 414, y + 5);
        Bar(g, 414, y + 25, 180, 6, overdriveTime > 0 ? overdriveTime / 7 : energy / 100, Brushes.Gold);
        g.DrawString(combo > 0 ? $"КОМБО x{combo}" : "КОМБО —", font, Brushes.SpringGreen, 614, y + 5);
        Bar(g, 614, y + 25, 125, 6, comboTimer / 3.5f, Brushes.SpringGreen);
        g.DrawString("F2: эффекты " + (effectsEnabled ? "ON" : "OFF"), font, Brushes.LightGray, 780, y + 9);
        // Маркер попадания и динамический прицел с учётом разброса.
        if (mouse.Y >= HudHeight && mouse.Y < y)
        {
            float r = 7 + bloom * 55;
            using Pen pen = new Pen(Color.FromArgb(210, Current.Color), 1.5f);
            g.DrawLine(pen, mouse.X - r - 6, mouse.Y, mouse.X - r, mouse.Y);
            g.DrawLine(pen, mouse.X + r, mouse.Y, mouse.X + r + 6, mouse.Y);
            g.DrawLine(pen, mouse.X, mouse.Y - r - 6, mouse.X, mouse.Y - r);
            g.DrawLine(pen, mouse.X, mouse.Y + r, mouse.X, mouse.Y + r + 6);
            if (hitMarker > 0)
            {
                for (int sx = -1; sx <= 1; sx += 2)
                    for (int sy = -1; sy <= 1; sy += 2)
                        g.DrawLine(Pens.White, mouse.X + sx * 4, mouse.Y + sy * 4, mouse.X + sx * 9, mouse.Y + sy * 9);
            }
        }
        if (boss != null)
        {
            string phase = boss.Health <= boss.MaxHealth * .5f ? "II" : "I";
            CenterText(g, $"{BossName}  •  ФАЗА {phase}", font, Brushes.White, new RectangleF(350, HudHeight + 32, 300, 22));
            using SolidBrush fill = new SolidBrush(BossColor);
            Bar(g, 350, HudHeight + 55, 300, 7, boss.Health / boss.MaxHealth, fill);
        }
    }
}
