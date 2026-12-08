using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Numerics;

namespace RobotGame2D;

enum BossKind { Sentinel, Mortar, Ram }

public partial class GameForm
{
    private bool bossFightStarted, heavyAttack;
    private Enemy? boss;
    private BossKind bossKind;
    private Vector2 chargeEnd;
    private bool charging;
    private int attackNumber, impactCount;
    private readonly Vector2[] impacts = new Vector2[3];
    private const float ImpactRadius = 64;

    private string BossName => bossKind switch
    {
        BossKind.Sentinel => "СТРАЖ",
        BossKind.Mortar => "МОРТИРА",
        _ => "ТАРАН"
    };

    private Color BossColor => bossKind switch
    {
        BossKind.Sentinel => Color.MediumPurple,
        BossKind.Mortar => Color.DarkOrange,
        _ => Color.DeepSkyBlue
    };

    private void StartBossFight()
    {
        bossFightStarted = true;
        bossKind = (BossKind)((wave / 5 - 1) % 3);
        attackNumber = impactCount = 0;
        charging = false;
        heavyAttack = false;
        waveEndDelay = 0;
        playerBullets.Clear();
        enemyBullets.Clear();
        float hp = (bossKind == BossKind.Ram ? 1120 : 880) * (1 + .075f * (wave - 5));
        boss = new Enemy
        {
            Type = EnemyType.Boss, Position = RandomNearPlayer(310, 420, 38),
            Health = hp, MaxHealth = hp, Radius = 36, Speed = 125,
            Range = bossKind == BossKind.Mortar ? 530 : 460,
            Cooldown = 1.35f, Damage = 16 + wave / 3, Reward = 450 + wave * 20,
            StrafeSign = 1
        };
        enemies.Add(boss);
        // Патроны доступны сразу, даже если предыдущая волна опустошила резерв.
        RefillAmmo(false);
        Ring(boss.Position, BossColor, 100, .65f);
        Notify($"ВНИМАНИЕ • {BossName}");
    }

    private Vector2 SupportSquad(Enemy medic, float dt, Vector2 forward, Vector2 side, float distance)
    {
        medic.RepairDelay = Math.Max(0, medic.RepairDelay - dt);
        Enemy? patient = null;
        float lowestFraction = 1;
        foreach (Enemy ally in enemies)
        {
            if (ReferenceEquals(ally, medic) || Vector2.DistanceSquared(ally.Position, medic.Position) > 320 * 320)
                continue;
            float fraction = ally.Health / ally.MaxHealth;
            if (fraction < lowestFraction)
            {
                lowestFraction = fraction;
                patient = ally;
            }
        }
        if (patient != null && Vector2.DistanceSquared(patient.Position, medic.Position) < 120 * 120 && medic.RepairDelay == 0)
        {
            patient.Health = Math.Min(patient.MaxHealth, patient.Health + patient.MaxHealth * .18f);
            medic.RepairDelay = 3.2f;
            Ring(patient.Position, Color.LimeGreen, 34, .35f);
            FloatText(patient.Position, "+ РЕМОНТ", Color.LimeGreen);
        }
        if (distance < 150) return -forward + side * .35f;
        if (patient != null) return Unit(patient.Position - forward * 65 - medic.Position);
        return side * .35f + forward * (distance > 245 ? 1 : 0);
    }

    private void UpdateBoss(Enemy en, float dt)
    {
        en.Flash = Math.Max(0, en.Flash - dt);
        en.Knockback *= MathF.Exp(-9 * dt);
        if (charging)
        {
            Vector2 previous = en.Position;
            Vector2 delta = chargeEnd - previous;
            float step = (heavyAttack ? 880 : 700) * dt;
            en.Position = delta.LengthSquared() <= step * step ? chargeEnd : previous + Unit(delta) * step;
            if (HitSegment(previous, en.Position, player, PlayerRadius + en.Radius, out _))
                TakeDamage(en.Damage + 8);
            if (en.Position == chargeEnd)
            {
                charging = false;
                Ring(en.Position, BossColor, 78, .35f);
                if (heavyAttack) FireBossVolley(en, 8, MathF.Tau / 8, 285);
                en.Cooldown = heavyAttack ? .9f : 1.45f;
            }
            return;
        }
        if (en.Telegraph > 0)
        {
            en.Telegraph = Math.Max(0, en.Telegraph - dt);
            if (en.Telegraph == 0) ReleaseBossAttack(en);
            return;
        }

        Vector2 forward = Unit(player - en.Position);
        float distance = Vector2.Distance(player, en.Position);
        float preferred = bossKind == BossKind.Mortar ? 330 : 210;
        Vector2 side = new Vector2(-forward.Y, forward.X) * en.StrafeSign;
        Vector2 move = forward * Math.Clamp((distance - preferred) / 80, -1, 1) + side * .35f;
        en.Position = ClampWorld(en.Position + (Unit(move) * en.Speed + en.Knockback) * dt, en.Radius);
        if (Vector2.DistanceSquared(en.Position, player) <= MathF.Pow(en.Radius + PlayerRadius, 2))
            TakeDamage(en.Damage);
        en.Cooldown -= dt;
        if (en.Cooldown > 0 || distance > en.Range) return;

        // Сохраняем рисунок атаки на момент предупреждения, даже если HP пересечёт 50%.
        heavyAttack = en.Health <= en.MaxHealth * .5f;
        en.LockedAim = Unit(player - en.Position);
        if (en.LockedAim == Vector2.Zero) en.LockedAim = Vector2.UnitX;
        attackNumber++;
        en.StrafeSign *= -1;
        switch (bossKind)
        {
            case BossKind.Sentinel:
                en.Telegraph = .72f;
                break;
            case BossKind.Mortar:
                impactCount = heavyAttack ? 3 : 2;
                Vector2 travel = velocity.LengthSquared() > 25 ? Unit(velocity) : side;
                impacts[0] = player;
                impacts[1] = ClampWorld(player + travel * 116, PlayerRadius);
                impacts[2] = ClampWorld(player - travel * 116, PlayerRadius);
                en.Telegraph = heavyAttack ? .83f : 1.05f;
                break;
            case BossKind.Ram:
                chargeEnd = ClampWorld(en.Position + en.LockedAim * (distance + 95), en.Radius);
                en.Telegraph = heavyAttack ? .65f : .85f;
                break;
        }
    }

    private int SentinelShots => heavyAttack && attackNumber % 2 == 0 ? 16 : heavyAttack ? 9 : 7;
    private float SentinelSpacing => SentinelShots == 16 ? MathF.Tau / 16 : .14f;

    private static Vector2 VolleyDirection(Vector2 aim, int index, int count, float spacing)
    {
        float angle = MathF.Atan2(aim.Y, aim.X) + (index - (count - 1) * .5f) * spacing;
        return new Vector2(MathF.Cos(angle), MathF.Sin(angle));
    }

    private void FireBossVolley(Enemy en, int count, float spacing, float speed)
    {
        for (int i = 0; i < count; i++)
        {
            Vector2 dir = VolleyDirection(en.LockedAim, i, count, spacing);
            enemyBullets.Add(new Projectile
            {
                Position = en.Position + dir * en.Radius, Velocity = dir * speed,
                Damage = en.Damage, Life = 2.4f, Radius = 6, Color = BossColor
            });
        }
    }

    private void ReleaseBossAttack(Enemy en)
    {
        switch (bossKind)
        {
            case BossKind.Sentinel:
                FireBossVolley(en, SentinelShots, SentinelSpacing, heavyAttack ? 395 : 350);
                break;
            case BossKind.Mortar:
                for (int i = 0; i < impactCount; i++)
                {
                    Ring(impacts[i], BossColor, ImpactRadius, .4f);
                    Burst(impacts[i], BossColor, 24, 55, 215, .4f);
                    if (Vector2.DistanceSquared(impacts[i], player) <= MathF.Pow(ImpactRadius + PlayerRadius, 2))
                        TakeDamage(en.Damage + 4);
                }
                break;
            case BossKind.Ram:
                charging = true;
                break;
        }
        Shake(5);
        en.Cooldown = heavyAttack ? 1.05f : 1.65f;
    }

    private void DrawBossWarning(Graphics g)
    {
        if (boss == null || boss.Telegraph <= 0) return;
        using Pen warning = new Pen(BossColor, 2) { DashStyle = DashStyle.Dash };
        switch (bossKind)
        {
            case BossKind.Sentinel:
                for (int i = 0; i < SentinelShots; i++)
                {
                    Vector2 dir = VolleyDirection(boss.LockedAim, i, SentinelShots, SentinelSpacing);
                    Line(g, warning, boss.Position, boss.Position + dir * 520);
                }
                break;
            case BossKind.Mortar:
                using (SolidBrush area = new SolidBrush(Color.FromArgb(48, BossColor)))
                    for (int i = 0; i < impactCount; i++)
                    {
                        Vector2 p = impacts[i];
                        Circle(g, area, p, ImpactRadius);
                        g.DrawEllipse(warning, p.X - ImpactRadius, p.Y - ImpactRadius, 2 * ImpactRadius, 2 * ImpactRadius);
                        Line(g, warning, p - Vector2.UnitX * 9, p + Vector2.UnitX * 9);
                        Line(g, warning, p - Vector2.UnitY * 9, p + Vector2.UnitY * 9);
                    }
                break;
            case BossKind.Ram:
                using (Pen path = new Pen(Color.FromArgb(54, BossColor), boss.Radius * 2)
                       { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    Line(g, path, boss.Position, chargeEnd);
                Line(g, warning, boss.Position, chargeEnd);
                break;
        }
    }

    private void DrawEnemyInsignia(Graphics g, Enemy en)
    {
        float x = en.Position.X, y = en.Position.Y;
        if (en.Type == EnemyType.Mechanic)
        {
            g.FillRectangle(Brushes.White, x - 9, y - 2, 18, 4);
            g.FillRectangle(Brushes.White, x - 2, y - 9, 4, 18);
        }
        else if (en.Type == EnemyType.Flanker)
        {
            Vector2 tip = en.Position + Unit(player - en.Position) * 12;
            Vector2 side = new Vector2(tip.Y - y, x - tip.X) * .65f;
            Line(g, Pens.White, tip, en.Position + side);
            Line(g, Pens.White, tip, en.Position - side);
        }
        else if (en.Type == EnemyType.Boss)
        {
            using Pen plate = new Pen(Color.WhiteSmoke, 3);
            if (bossKind == BossKind.Sentinel) g.DrawPolygon(plate, new PointF[] {
                new(x, y - 24), new(x + 24, y), new(x, y + 24), new(x - 24, y) });
            else if (bossKind == BossKind.Mortar)
            {
                g.DrawEllipse(plate, x - 22, y - 22, 44, 44);
                g.DrawEllipse(plate, x - 12, y - 12, 24, 24);
            }
            else
            {
                Vector2 dir = en.Telegraph > 0 || charging ? en.LockedAim : Unit(player - en.Position);
                Vector2 side = new Vector2(-dir.Y, dir.X);
                for (int offset = -10; offset <= 10; offset += 20)
                {
                    Vector2 tip = en.Position + dir * (offset + 12);
                    Line(g, plate, tip, tip - dir * 13 + side * 16);
                    Line(g, plate, tip, tip - dir * 13 - side * 16);
                }
            }
        }
    }
}
