using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Numerics;
using System.Windows.Forms;

namespace RobotGame2D;

static class Program
{
    [STAThread]
    static void Main()
    {
        ApplicationConfiguration.Initialize();
        Application.Run(new GameForm());
    }
}

// Описание оружия и его текущее состояние.
sealed class Weapon
{
    public readonly string Name;
    public readonly int Price, UnlockScore, Capacity, MaxReserve, Damage, Pellets;
    public readonly float FireDelay, ReloadTime, BulletSpeed, Spread;
    public readonly Color Color;
    public bool Owned;
    public int Magazine, Reserve;

    public Weapon(string name, int price, int unlockScore, int capacity,
        int maxReserve, int damage, int pellets, float fireDelay,
        float reloadTime, float bulletSpeed, float spread, Color color)
    {
        Name = name; Price = price; UnlockScore = unlockScore;
        Capacity = capacity; MaxReserve = maxReserve; Damage = damage;
        Pellets = pellets; FireDelay = fireDelay; ReloadTime = reloadTime;
        BulletSpeed = bulletSpeed; Spread = spread; Color = color;
    }

    public void Unlock()
    {
        Owned = true;
        Magazine = Capacity;
        Reserve = MaxReserve;
    }
}

enum EnemyType { Hunter, Striker, Sniper, Tank, Flanker, Mechanic, Boss }
enum GameState { Playing, Shop, Dead, Paused }
enum ItemType { Ammo, Medkit, Armor }

sealed class Enemy
{
    public Vector2 Position;
    public EnemyType Type;
    public float Health, MaxHealth, Speed, Radius, Range, Cooldown, DodgeTime;
    public float TurnTime, StrafeSign, Flash, Telegraph;
    public Vector2 Knockback, LockedAim;
    public Vector2 DodgeDirection;
    public float RepairDelay;
    public int Damage, Reward;
}

sealed class Projectile
{
    public Vector2 Position, Velocity;
    public int Damage;
    public float Life, Radius, Blast;
    public bool Critical;
    public Color Color;
}

sealed class Pickup
{
    public Vector2 Position;
    public ItemType Type;
}

public partial class GameForm : Form
{
    // Все скорости заданы в пикселях в секунду, таймеры — в секундах.
    private const int HudHeight = 92;
    private const float PlayerRadius = 18f;
    private const int MaxArmor = 100;

    private readonly Random rnd = new Random();
    private readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
    private readonly Stopwatch clock = new Stopwatch();
    private readonly HashSet<Keys> keys = new HashSet<Keys>();
    private readonly List<Enemy> enemies = new List<Enemy>();
    private readonly List<Projectile> playerBullets = new List<Projectile>();
    private readonly List<Projectile> enemyBullets = new List<Projectile>();
    private readonly List<Pickup> items = new List<Pickup>();
    private Weapon[] weapons = Array.Empty<Weapon>();

    private Vector2 player, velocity, camera, aim = Vector2.UnitX;
    private Point mouse;
    private bool leftDown, rightDown;
    private GameState state;
    private int wave, score, credits, remainingToSpawn, waveTotal, killedThisWave;
    private int maxHealth, health, armor, selected, damageLevel, speedLevel, healthLevel, armorLevel;
    private float worldWidth, worldHeight, fireTimer, reloadTimer, hurtTimer;
    private float spawnTimer, ammoTimer, medkitTimer, armorTimer, messageTimer, waveEndDelay;
    private string message = "";

    private Weapon Current => weapons[selected];
    private int ViewHeight => Math.Max(1, ClientSize.Height - HudHeight - 54);
    private bool MouseInArena => mouse.Y >= HudHeight && mouse.Y < HudHeight + ViewHeight;
    private int DamagePrice => 180 + damageLevel * 100;
    private int SpeedPrice => 160 + speedLevel * 90;
    private int HealthPrice => 180 + healthLevel * 100;
    private int ArmorPrice => 150 + armorLevel * 80;

    public GameForm()
    {
        Text = "Robot Arena — Осада";
        ClientSize = new Size(1000, 720);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        DoubleBuffered = true;
        KeyPreview = true;
        BackColor = Color.FromArgb(21, 25, 33);
        Cursor = Cursors.Cross;

        KeyDown += HandleKeyDown;
        KeyUp += (s, e) => keys.Remove(e.KeyCode);
        MouseMove += (s, e) => mouse = e.Location;
        MouseDown += (s, e) =>
        {
            mouse = e.Location;
            if (state == GameState.Shop && e.Button == MouseButtons.Left)
            {
                ShopClick(e.Location);
                return;
            }
            if (state != GameState.Playing) return;
            if (e.Button == MouseButtons.Left && MouseInArena) leftDown = true;
            if (e.Button == MouseButtons.Right && MouseInArena) rightDown = true;
            Capture = leftDown || rightDown;
        };
        MouseUp += (s, e) =>
        {
            if (e.Button == MouseButtons.Left) leftDown = false;
            if (e.Button == MouseButtons.Right) rightDown = false;
            if (!leftDown && !rightDown) Capture = false;
        };
        MouseCaptureChanged += (s, e) => { if (!Capture) { leftDown = false; rightDown = false; } };
        ResetGame();
        timer.Interval = 16;
        timer.Tick += UpdateGame;
        clock.Start();
        timer.Start();
    }

    private void ResetGame()
    {
        weapons = new Weapon[]
        {
            // Название, цена, порог счёта, магазин, запас, урон, пуль,
            // задержка стрельбы, перезарядка, скорость пули, разброс, цвет.
            new Weapon("Пистолет", 0, 0, 12, 30, 34, 1, .24f, .8f, 880, 0, Color.Cyan),
            new Weapon("Автомат", 200, 200, 30, 90, 22, 1, .085f, 1.35f, 1050, .045f, Color.DeepSkyBlue),
            new Weapon("Дробовик", 350, 400, 6, 24, 19, 7, .65f, 1.7f, 760, .105f, Color.Gold),
            new Weapon("Импульсная винтовка", 650, 900, 20, 80, 68, 1, .19f, 1.5f, 1300, .012f, Color.MediumPurple),
            new Weapon("Плазменная пушка", 1100, 1800, 10, 40, 120, 1, .32f, 1.9f, 950, 0, Color.SpringGreen)
        };
        weapons[0].Unlock();
        wave = score = credits = selected = 0;
        damageLevel = speedLevel = healthLevel = armorLevel = 0;
        maxHealth = health = 100; armor = 0;
        worldWidth = 1100; worldHeight = 800;
        player = new Vector2(worldWidth / 2, worldHeight / 2);
        aim = Vector2.UnitX;
        mouse = new Point(ClientSize.Width / 2 + 80, HudHeight + ViewHeight / 2);
        messageTimer = 0;
        ResetAction();
        StartWave();
    }

    private void ClearInput()
    {
        keys.Clear(); leftDown = rightDown = false; Capture = false;
        velocity = Vector2.Zero;
    }

    private void HandleKeyDown(object? sender, KeyEventArgs e)
    {
        if (!keys.Add(e.KeyCode)) return; // Игнорируем автоповтор клавиш.
        if (state == GameState.Dead)
        {
            if (e.KeyCode == Keys.R) ResetGame();
            return;
        }
        if (state == GameState.Shop)
        {
            if (e.KeyCode == Keys.Enter) StartWave();
            return;
        }
        if (e.KeyCode == Keys.Escape || e.KeyCode == Keys.P)
        {
            state = state == GameState.Playing ? GameState.Paused : GameState.Playing;
            leftDown = rightDown = false; Capture = false;
            Cursor = state == GameState.Playing ? Cursors.Cross : Cursors.Default;
            return;
        }
        if (state != GameState.Playing) return;
        if (e.KeyCode == Keys.R) StartReload();
        if (e.KeyCode == Keys.Space) StartDash();
        if (e.KeyCode == Keys.Q) UsePulse();
        if (e.KeyCode == Keys.F) UseOverdrive();
        if (e.KeyCode == Keys.F2) { effectsEnabled = !effectsEnabled; shakeOffset = Vector2.Zero; }
        int k = (int)e.KeyCode;
        if (k >= (int)Keys.D1 && k <= (int)Keys.D5) SelectWeapon(k - (int)Keys.D1);
        if (k >= (int)Keys.NumPad1 && k <= (int)Keys.NumPad5) SelectWeapon(k - (int)Keys.NumPad1);
    }

    private void SelectWeapon(int index)
    {
        if (!weapons[index].Owned) { Notify("Сначала купите оружие в магазине"); return; }
        if (selected == index) return;
        selected = index;
        recoil = 0; bloom = 0;
        reloadTimer = 0; // Отменяем незавершённую перезарядку.
        // fireTimer не сбрасывается: нельзя обходить задержку сменой оружия.
    }

    private void StartWave()
    {
        wave++;
        // Ограничиваем размер мира, чтобы очень поздние волны оставались играбельными.
        worldWidth = Math.Min(3600, 1100 + (wave - 1) * 220f);
        worldHeight = Math.Min(2600, 800 + (wave - 1) * 160f);
        player = new Vector2(worldWidth / 2, worldHeight / 2);
        enemies.Clear(); items.Clear(); playerBullets.Clear(); enemyBullets.Clear();
        ClearInput();
        bossFightStarted = false;
        boss = null;
        waveTotal = Math.Min(120, 8 + (wave - 1) * 4);
        remainingToSpawn = waveTotal; killedThisWave = 0; waveEndDelay = 0;
        spawnTimer = 0; fireTimer = reloadTimer = hurtTimer = 0;
        ammoTimer = 4; medkitTimer = 9; armorTimer = 15;
        messageTimer = 0;
        ClearActionWave();
        state = GameState.Playing;
        Cursor = Cursors.Cross;
        UpdateCamera();
        SpawnItem(ItemType.Ammo);
        SpawnItem(ItemType.Medkit);
        Notify($"ВОЛНА {wave}");
    }

    private void EndWave()
    {
        // Бонус выдаётся только один раз при переходе в магазин.
        int bonus = 80 + wave * 20;
        credits += bonus;
        playerBullets.Clear(); enemyBullets.Clear(); items.Clear();
        ClearInput(); reloadTimer = 0;
        ClearActionWave();
        state = GameState.Shop;
        Cursor = Cursors.Default;
        Notify($"Волна пройдена! Бонус: +{bonus} CR");
    }

    private static Vector2 Unit(Vector2 v)
    {
        float len = v.Length();
        return len > .001f ? v / len : Vector2.Zero;
    }

    private Vector2 ClampWorld(Vector2 p, float margin)
    {
        return new Vector2(Math.Clamp(p.X, margin, worldWidth - margin),
                           Math.Clamp(p.Y, margin, worldHeight - margin));
    }

    private Vector2 MouseWorld() => camera - shakeOffset + new Vector2(mouse.X, mouse.Y - HudHeight);

    private void UpdateCamera()
    {
        camera.X = Math.Clamp(player.X - ClientSize.Width / 2f, 0, Math.Max(0, worldWidth - ClientSize.Width));
        camera.Y = Math.Clamp(player.Y - ViewHeight / 2f, 0, Math.Max(0, worldHeight - ViewHeight));
    }

    private Vector2 RandomNearPlayer(float min, float max, float margin)
    {
        Vector2 best = ClampWorld(player + new Vector2(max, 0), margin);
        for (int i = 0; i < 32; i++)
        {
            float a = (float)rnd.NextDouble() * MathF.Tau;
            float r = min + (float)rnd.NextDouble() * (max - min);
            Vector2 p = ClampWorld(player + new Vector2(MathF.Cos(a), MathF.Sin(a)) * r, margin);
            if (Vector2.Distance(p, player) >= min * .85f) return p;
            if (Vector2.DistanceSquared(p, player) > Vector2.DistanceSquared(best, player)) best = p;
        }
        return best;
    }

    private void MovePlayer(float dt)
    {
        Vector2 direction = Vector2.Zero;
        if (keys.Contains(Keys.W) || keys.Contains(Keys.Up)) direction.Y--;
        if (keys.Contains(Keys.S) || keys.Contains(Keys.Down)) direction.Y++;
        if (keys.Contains(Keys.A) || keys.Contains(Keys.Left)) direction.X--;
        if (keys.Contains(Keys.D) || keys.Contains(Keys.Right)) direction.X++;
        if (direction == Vector2.Zero && rightDown && MouseInArena)
        {
            Vector2 toMouse = MouseWorld() - player;
            if (toMouse.Length() > 8) direction = toMouse;
        }
        Vector2 old = player;
        if (dashTime > 0)
        {
            player = ClampWorld(player + dashDirection * 960 * Math.Min(dt, dashTime), PlayerRadius + 2);
            Burst(player, Color.DeepSkyBlue, 3, 35, 95, .22f);
        }
        else
        {
            float boost = overdriveTime > 0 ? 1.2f : 1;
            player = ClampWorld(player + (Unit(direction) * (310 + speedLevel * 20) * boost + playerKick) * dt, PlayerRadius + 2);
        }
        velocity = (player - old) / dt;
        UpdateCamera();
        if (MouseInArena)
        {
            Vector2 newAim = Unit(MouseWorld() - player);
            if (newAim != Vector2.Zero) aim = newAim;
        }
    }

    private void StartReload()
    {
        if (reloadTimer > 0 || Current.Magazine == Current.Capacity || Current.Reserve == 0) return;
        reloadDuration = Current.ReloadTime * (overdriveTime > 0 ? .65f : 1f);
        reloadTimer = reloadDuration;
    }

    private void UpdateWeapon(float dt)
    {
        fireTimer = Math.Max(0, fireTimer - dt);
        if (reloadTimer > 0)
        {
            reloadTimer -= dt;
            if (reloadTimer <= 0)
            {
                int amount = Math.Min(Current.Capacity - Current.Magazine, Current.Reserve);
                Current.Magazine += amount;
                Current.Reserve -= amount;
                reloadTimer = 0;
            }
            return;
        }
        if (!leftDown || !MouseInArena || fireTimer > 0) return;
        if (Current.Magazine == 0) { StartReload(); return; }
        Current.Magazine--;
        fireTimer = Current.FireDelay * (overdriveTime > 0 ? .65f : 1f);
        float kick = selected == 2 ? .18f : selected == 4 ? .14f : selected == 1 ? .045f : .085f;
        recoil = Math.Clamp(recoil + kick * (rnd.Next(2) == 0 ? -1 : 1), -.24f, .24f);
        bloom = Math.Min(.28f, bloom + kick * .55f);
        playerKick -= aim * (selected == 2 ? 150 : selected == 4 ? 125 : 45);
        muzzleTime = .065f;
        Shake(selected == 2 || selected == 4 ? 7 : 2.5f);
        Burst(player + aim * 30, Current.Color, selected == 2 ? 14 : 6, 70, 220, .22f);
        float angle = MathF.Atan2(aim.Y, aim.X) + recoil;
        for (int i = 0; i < Current.Pellets; i++)
        {
            float offset = Current.Pellets > 1
                ? (i - (Current.Pellets - 1) / 2f) * Current.Spread
                : ((float)rnd.NextDouble() - .5f) * Current.Spread;
            offset += ((float)rnd.NextDouble() - .5f) * bloom;
            Vector2 dir = new Vector2(MathF.Cos(angle + offset), MathF.Sin(angle + offset));
            bool critical = rnd.NextDouble() < .10 + criticalLevel * .035;
            playerBullets.Add(new Projectile
            {
                Position = player + dir * 20,
                Critical = critical, Blast = selected == 4 ? 78 : 0,
                Velocity = dir * Current.BulletSpeed,
                Damage = (int)MathF.Round(Current.Damage * (1 + .18f * damageLevel) * (critical ? 1.75f : 1) * (overdriveTime > 0 ? 1.25f : 1)),
                Life = Current.Pellets > 1 ? .55f : 1.25f,
                Radius = selected == 4 ? 7 : 3,
                Color = Current.Color
            });
        }
    }

    private void SpawnEnemy()
    {
        int roll = rnd.Next(100);
        EnemyType type = EnemyType.Hunter;
        if (wave >= 3 && roll >= 90 && !enemies.Exists(e => e.Type == EnemyType.Mechanic)) type = EnemyType.Mechanic;
        else if (wave >= 2 && roll >= 69) type = EnemyType.Flanker;
        else if (wave >= 4 && roll < 18) type = EnemyType.Tank;
        else if (wave >= 3 && roll < 40) type = EnemyType.Sniper;
        else if (wave >= 2 && roll < 68) type = EnemyType.Striker;
        float scale = 1 + .13f * (wave - 1);
        Enemy en = new Enemy
        {
            Type = type, Position = RandomNearPlayer(300, 490, 28),
            Cooldown = .65f + (float)rnd.NextDouble() * 1.3f,
            StrafeSign = rnd.Next(2) == 0 ? -1 : 1,
            TurnTime = 1 + (float)rnd.NextDouble() * 2
        };
        switch (type)
        {
            case EnemyType.Flanker:
                en.MaxHealth = 70; en.Speed = 180; en.Radius = 14; en.Range = 240; en.Damage = 9; en.Reward = 90; break;
            case EnemyType.Mechanic:
                en.MaxHealth = 76; en.Speed = 130; en.Radius = 17; en.Range = 215; en.Damage = 7; en.Reward = 110; break;
            case EnemyType.Hunter:
                en.MaxHealth = 58; en.Speed = 115; en.Radius = 15; en.Range = 155; en.Damage = 8; en.Reward = 60; break;
            case EnemyType.Striker:
                en.MaxHealth = 85; en.Speed = 145; en.Radius = 16; en.Range = 245; en.Damage = 10; en.Reward = 85; break;
            case EnemyType.Sniper:
                en.MaxHealth = 65; en.Speed = 100; en.Radius = 15; en.Range = 390; en.Damage = 15; en.Reward = 100; break;
            case EnemyType.Tank:
                en.MaxHealth = 200; en.Speed = 75; en.Radius = 23; en.Range = 230; en.Damage = 18; en.Reward = 130; break;
        }
        en.MaxHealth *= scale;
        en.Health = en.MaxHealth;
        en.Speed *= Math.Min(1.75f, 1 + .045f * (wave - 1));
        en.Damage += (wave - 1) / 2;
        enemies.Add(en);
        Ring(en.Position, Color.OrangeRed, en.Radius + 30, .45f);
        remainingToSpawn--;
    }

    // ИИ: проверка, приблизится ли игровая пуля к врагу в следующие доли секунды.
    private Vector2 FindDodge(Enemy en)
    {
        float bestTime = .32f;
        Vector2 dodge = Vector2.Zero;
        foreach (Projectile p in playerBullets)
        {
            Vector2 rel = en.Position - p.Position;
            float vv = p.Velocity.LengthSquared();
            if (vv < 1) continue;
            float t = Vector2.Dot(rel, p.Velocity) / vv;
            if (t <= 0 || t >= bestTime || t > p.Life) continue;
            Vector2 closest = p.Position + p.Velocity * t;
            if (Vector2.DistanceSquared(closest, en.Position) > MathF.Pow(en.Radius + p.Radius + 16, 2)) continue;
            Vector2 side = Unit(new Vector2(-p.Velocity.Y, p.Velocity.X));
            if (Vector2.Dot(side, en.Position - closest) < 0) side = -side;
            // Выбираем другую сторону, если рядом граница арены.
            Vector2 test = en.Position + side * 75;
            if (Vector2.DistanceSquared(test, ClampWorld(test, en.Radius)) > 100) side = -side;
            bestTime = t; dodge = side;
        }
        return dodge;
    }

    private void UpdateEnemies(float dt)
    {
        spawnTimer -= dt;
        int cap = Math.Min(24, 6 + wave);
        if (remainingToSpawn > 0 && enemies.Count < cap && spawnTimer <= 0)
        {
            int squadSize = wave >= 6 ? 3 : wave >= 2 ? 2 : 1;
            for (int i = 0; i < squadSize && remainingToSpawn > 0 && enemies.Count < cap; i++)
                SpawnEnemy();
            spawnTimer = Math.Max(.55f, .82f - wave * .015f);
        }
        foreach (Enemy en in enemies)
        {
            Vector2 toPlayer = player - en.Position;
            float dist = toPlayer.Length();
            Vector2 forward = Unit(toPlayer);
            Vector2 side = new Vector2(-forward.Y, forward.X) * en.StrafeSign;
            if (en.Type == EnemyType.Boss)
            {
                UpdateBoss(en, dt);
                if (state != GameState.Playing) return;
                continue;
            }
            en.TurnTime -= dt;
            if (en.TurnTime <= 0)
            {
                en.StrafeSign *= -1;
                en.TurnTime = .8f + (float)rnd.NextDouble() * 2;
            }
            Vector2 move;
            switch (en.Type)
            {
                case EnemyType.Striker:
                    move = side * .85f + forward * (dist > 260 ? .9f : dist < 150 ? -.9f : .05f);
                    break;
                case EnemyType.Sniper:
                    move = side * .45f + forward * (dist > 360 ? 1f : dist < 280 ? -1f : 0f);
                    break;
                case EnemyType.Flanker:
                    // Перехватывает игрока сбоку. Возле стены выбирает свободную сторону.
                    Vector2 intercept = player + velocity * .28f;
                    Vector2 flank = intercept + side * 155;
                    if (Vector2.DistanceSquared(flank, ClampWorld(flank, en.Radius)) > 60 * 60)
                        flank = intercept - side * 155;
                    move = Unit(ClampWorld(flank, en.Radius) - en.Position);
                    break;
                case EnemyType.Mechanic:
                    move = SupportSquad(en, dt, forward, side, dist);
                    break;
                case EnemyType.Tank:
                    move = dist > PlayerRadius + en.Radius ? forward : Vector2.Zero;
                    break;
                default:
                    move = dist > PlayerRadius + en.Radius ? forward + side * .15f : Vector2.Zero;
                    break;
            }

            // Маневрирование: более поздние волны реагируют на пули чаще.
            en.DodgeTime = Math.Max(0, en.DodgeTime - dt);
            if (en.Type != EnemyType.Tank && en.Type != EnemyType.Boss && en.DodgeTime == 0)
            {
                float reaction = Math.Min(11, 3.5f + wave * .55f);
                if (rnd.NextDouble() < reaction * dt)
                {
                    Vector2 dodge = FindDodge(en);
                    if (dodge != Vector2.Zero)
                    {
                        en.DodgeDirection = dodge;
                        en.DodgeTime = .26f;
                    }
                }
            }
            if (en.DodgeTime > 0) move = en.DodgeDirection * 1.65f + Unit(move) * .25f;

            // Отталкивание соседей, чтобы враги не собирались в одну точку.
            Vector2 separation = Vector2.Zero;
            foreach (Enemy other in enemies)
            {
                if (ReferenceEquals(en, other)) continue;
                Vector2 delta = en.Position - other.Position;
                float d = delta.Length();
                float limit = en.Radius + other.Radius + 12;
                if (d > .001f && d < limit) separation += delta / d * (1 - d / limit) * 2;
                else if (d <= .001f) separation += new Vector2(en.StrafeSign, 0);
            }
            move += separation;
            if (move.LengthSquared() > 1) move = Unit(move);
            float multiplier = en.DodgeTime > 0 ? 1.6f : 1;
            en.Flash = Math.Max(0, en.Flash - dt);
            en.Knockback *= MathF.Exp(-9 * dt);
            if (en.Telegraph > 0) move *= .25f;
            en.Position = ClampWorld(en.Position + (move * en.Speed * multiplier + en.Knockback) * dt, en.Radius);
            toPlayer = player - en.Position;
            dist = toPlayer.Length();
            if (dist <= PlayerRadius + en.Radius + 2) TakeDamage(en.Damage);
            if (state != GameState.Playing) return;

            en.Cooldown -= dt;
            if (dist < en.Range && en.Cooldown <= 0 && dist > .1f)
            {
                float bulletSpeed = en.Type == EnemyType.Sniper ? 420 : en.Type == EnemyType.Tank ? 245 : 300;
                Vector2 target = player;
                if (en.Type == EnemyType.Sniper || en.Type == EnemyType.Striker)
                {
                    float lead = Math.Min(.42f, dist / bulletSpeed) * (en.Type == EnemyType.Sniper ? .7f : .35f);
                    target += velocity * lead;
                }
                Vector2 shotDir = Unit(target - en.Position);
                if (shotDir == Vector2.Zero) shotDir = Unit(toPlayer);
                enemyBullets.Add(new Projectile
                {
                    Position = en.Position + shotDir * en.Radius,
                    Velocity = shotDir * bulletSpeed,
                    Damage = en.Damage, Radius = en.Type == EnemyType.Tank ? 6 : 4,
                    Life = 2.4f, Color = Color.OrangeRed
                });
                float delay = en.Type == EnemyType.Sniper ? 2.4f : en.Type == EnemyType.Hunter ? 2.8f : 1.65f;
                Burst(en.Position + shotDir * en.Radius, Color.OrangeRed, 5, 45, 130, .2f);
                en.Cooldown = Math.Max(.75f, delay / (1 + .035f * (wave - 1))) + (float)rnd.NextDouble() * .55f;
            }
        }
    }

    private void TakeDamage(int amount)
    {
        if (hurtTimer > 0 || dashTime > 0 || state != GameState.Playing) return;
        // Броня поглощает часть урона, но расходуется при каждом попадании.
        float absorb = Math.Min(.85f, .6f + .05f * armorLevel);
        int blocked = Math.Min(armor, (int)MathF.Ceiling(amount * absorb));
        armor -= blocked;
        health = Math.Max(0, health - (amount - blocked));
        hurtTimer = .40f;
        damageFlash = .24f;
        Shake(10);
        Burst(player, blocked > 0 ? Color.DeepSkyBlue : Color.OrangeRed, 14, 70, 240, .35f);
        FloatText(player, $"-{amount - blocked} HP", Color.OrangeRed);
        if (health == 0)
        {
            state = GameState.Dead;
            ClearInput(); Cursor = Cursors.Default;
        }
    }

    // Пересечение отрезка движения пули с кругом: пуля не пролетает сквозь цель.
    private static bool HitSegment(Vector2 from, Vector2 to, Vector2 center, float radius, out float t)
    {
        Vector2 d = to - from, f = from - center;
        float a = d.LengthSquared(), c = f.LengthSquared() - radius * radius;
        t = 0;
        if (c <= 0) return true;
        if (a < .000001f) return false;
        float b = 2 * Vector2.Dot(f, d);
        float discriminant = b * b - 4 * a * c;
        if (discriminant < 0) return false;
        t = (-b - MathF.Sqrt(discriminant)) / (2 * a);
        return t >= 0 && t <= 1;
    }

    private bool OutsideWorld(Vector2 p) => p.X < 0 || p.Y < 0 || p.X > worldWidth || p.Y > worldHeight;

    private void UpdateProjectiles(float dt)
    {
        for (int i = playerBullets.Count - 1; i >= 0; i--)
        {
            Projectile p = playerBullets[i];
            Vector2 old = p.Position;
            p.Position += p.Velocity * Math.Min(dt, p.Life);
            p.Life -= dt;
            Enemy? hit = null;
            float nearest = float.PositiveInfinity;
            foreach (Enemy en in enemies)
            {
                if (HitSegment(old, p.Position, en.Position, en.Radius + p.Radius, out float t) && t < nearest)
                { hit = en; nearest = t; }
            }
            if (hit != null)
            {
                Vector2 impact = Vector2.Lerp(old, p.Position, nearest);
                playerBullets.RemoveAt(i);
                hitMarker = .12f;
                DamageEnemy(hit, p.Damage, Unit(p.Velocity), p.Critical);
                if (p.Blast > 0) Explode(impact, p.Blast, p.Damage / 2, hit);
                continue;
            }
            if (p.Life <= 0 || OutsideWorld(p.Position))
            {
                playerBullets.RemoveAt(i);
                if (p.Blast > 0 && !OutsideWorld(p.Position)) Explode(p.Position, p.Blast, p.Damage / 2, null);
            }
        }
        for (int i = enemyBullets.Count - 1; i >= 0; i--)
        {
            Projectile p = enemyBullets[i];
            Vector2 old = p.Position;
            p.Position += p.Velocity * Math.Min(dt, p.Life);
            p.Life -= dt;
            if (HitSegment(old, p.Position, player, PlayerRadius + p.Radius, out _))
            {
                enemyBullets.RemoveAt(i);
                TakeDamage(p.Damage);
                if (state != GameState.Playing) return;
            }
            else if (p.Life <= 0 || OutsideWorld(p.Position)) enemyBullets.RemoveAt(i);
        }
    }

    private void SpawnItem(ItemType type) => DropItem(RandomNearPlayer(110, 340, 20), type);

    private void DropItem(Vector2 position, ItemType type)
    {
        int count = 0;
        foreach (Pickup item in items) if (item.Type == type) count++;
        int limit = type == ItemType.Ammo ? 5 : type == ItemType.Medkit ? 3 : 2;
        if (count < limit) items.Add(new Pickup { Position = ClampWorld(position, 16), Type = type });
    }

    private bool RefillAmmo(bool full)
    {
        bool changed = false;
        foreach (Weapon w in weapons)
        {
            if (!w.Owned || w.Reserve == w.MaxReserve) continue;
            w.Reserve = Math.Min(w.MaxReserve, w.Reserve + (full ? w.MaxReserve : Math.Max(w.Capacity, w.MaxReserve / 3)));
            changed = true;
        }
        return changed;
    }

    private void UpdateItems(float dt)
    {
        ammoTimer -= dt; medkitTimer -= dt; armorTimer -= dt;
        if (ammoTimer <= 0) { SpawnItem(ItemType.Ammo); ammoTimer = 4; }
        if (medkitTimer <= 0) { SpawnItem(ItemType.Medkit); medkitTimer = 9; }
        if (armorTimer <= 0) { SpawnItem(ItemType.Armor); armorTimer = 15; }
        for (int i = items.Count - 1; i >= 0; i--)
        {
            Pickup item = items[i];
            if (Vector2.DistanceSquared(player, item.Position) > 31 * 31) continue;
            bool used = false;
            switch (item.Type)
            {
                case ItemType.Ammo: used = RefillAmmo(false); if (used) Notify("Боеприпасы пополнены"); break;
                case ItemType.Medkit: if (health < maxHealth) { health = Math.Min(maxHealth, health + 30); used = true; Notify("Аптечка: +30 HP (до максимума)"); } break;
                case ItemType.Armor: if (armor < MaxArmor) { armor = Math.Min(MaxArmor, armor + 25); used = true; Notify("Броня пополнена"); } break;
            }
            if (used)
            {
                Burst(item.Position, Color.SpringGreen, 15, 40, 160, .45f);
                Ring(item.Position, Color.SpringGreen, 45, .35f);
                items.RemoveAt(i);
            }
        }
    }

    private void Notify(string text) { message = text; messageTimer = 2.5f; }

    private void UpdateGame(object? sender, EventArgs e)
    {
        // Реальное время, а не количество вызовов Timer.Tick.
        float dt = Math.Clamp((float)clock.Elapsed.TotalSeconds, .001f, .05f);
        clock.Restart();
        AdvanceGame(dt);
        Invalidate();
    }

    private void AdvanceGame(float dt)
    {
        messageTimer = Math.Max(0, messageTimer - dt);
        if (state == GameState.Playing)
        {
            hurtTimer = Math.Max(0, hurtTimer - dt);
            UpdateAction(dt);
            MovePlayer(dt);
            UpdateItems(dt);
            UpdateWeapon(dt);
            UpdateEnemies(dt);
            if (state == GameState.Playing) UpdateProjectiles(dt);
            dashTime = Math.Max(0, dashTime - dt);
            if (state == GameState.Playing && remainingToSpawn == 0 && enemies.Count == 0)
            {
                if (waveEndDelay == 0) enemyBullets.Clear();
                waveEndDelay += dt;
                if (waveEndDelay >= 1.1f)
                {
                    if (wave % 5 == 0 && !bossFightStarted) StartBossFight();
                    else EndWave();
                }
            }
        }
    }

    // Магазин. Покупки доступны между волнами; счёт при этом не уменьшается.
    private Rectangle ShopWeaponRect(int i) => new Rectangle(34, 132 + i * 64, 452, 56);
    private Rectangle ShopUpgradeRect(int i) => new Rectangle(514, 132 + i * 54, 452, 48);
    private Rectangle NextWaveRect => new Rectangle(310, 610, 380, 50);

    private void ShopClick(Point p)
    {
        if (NextWaveRect.Contains(p)) { StartWave(); return; }
        for (int i = 0; i < weapons.Length; i++)
        {
            if (!ShopWeaponRect(i).Contains(p)) continue;
            Weapon w = weapons[i];
            if (w.Owned) { SelectWeapon(i); Notify(w.Name + " выбрано"); return; }
            if (score < w.UnlockScore) { Notify("Недостаточный общий счёт"); return; }
            if (!Pay(w.Price)) return;
            w.Unlock(); SelectWeapon(i);
            Notify(w.Name + " куплено");
            return;
        }
        if (new Rectangle(34, 458, 452, 56).Contains(p))
        {
            if (criticalLevel >= 5) { Notify("Максимум критического удара"); return; }
            if (Pay(220 + criticalLevel * 120)) { criticalLevel++; Notify("Шанс критического удара увеличен"); }
            return;
        }
        if (new Rectangle(34, 520, 452, 48).Contains(p))
        {
            if (dashLevel >= 4) { Notify("Максимум рывка"); return; }
            if (Pay(200 + dashLevel * 110)) { dashLevel++; Notify("Рывок восстанавливается быстрее"); }
            return;
        }
        for (int i = 0; i < 7; i++)
        {
            if (!ShopUpgradeRect(i).Contains(p)) continue;
            switch (i)
            {
                case 0:
                    bool missing = false;
                    foreach (Weapon w in weapons) if (w.Owned && w.Reserve < w.MaxReserve) missing = true;
                    if (!missing) { Notify("Запасы уже полные"); break; }
                    if (Pay(100)) { RefillAmmo(true); Notify("Запасы всех купленных стволов пополнены"); }
                    break;
                case 1:
                    if (health == maxHealth) { Notify("Здоровье уже полное"); break; }
                    if (Pay(90)) { health = Math.Min(maxHealth, health + 50); Notify("Здоровье восстановлено"); }
                    break;
                case 2:
                    if (armor == MaxArmor) { Notify("Броня уже полная"); break; }
                    if (Pay(120)) { armor = Math.Min(MaxArmor, armor + 50); Notify("Броня пополнена"); }
                    break;
                case 3:
                    if (damageLevel >= 15) { Notify("Максимальный уровень улучшения"); break; }
                    if (Pay(DamagePrice)) { damageLevel++; Notify("Урон увеличен"); }
                    break;
                case 4:
                    if (speedLevel >= 10) { Notify("Максимальный уровень улучшения"); break; }
                    if (Pay(SpeedPrice)) { speedLevel++; Notify("Скорость увеличена"); }
                    break;
                case 5:
                    if (healthLevel >= 10) { Notify("Максимальный уровень улучшения"); break; }
                    if (Pay(HealthPrice)) { healthLevel++; maxHealth += 20; health += 20; Notify("Максимум HP увеличен"); }
                    break;
                case 6:
                    if (armorLevel >= 5) { Notify("Максимальный уровень улучшения"); break; }
                    if (Pay(ArmorPrice)) { armorLevel++; Notify("Поглощение урона бронёй увеличено"); }
                    break;
            }
            return;
        }
    }

    private bool Pay(int price)
    {
        if (credits < price) { Notify("Недостаточно кредитов"); return false; }
        credits -= price;
        return true;
    }

    // Отрисовка: сначала мир в мировых координатах, затем HUD в координатах окна.
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (weapons.Length == 0) return;
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        GraphicsState saved = g.Save();
        g.SetClip(new Rectangle(0, HudHeight, ClientSize.Width, ViewHeight));
        g.TranslateTransform(-camera.X + shakeOffset.X, HudHeight - camera.Y + shakeOffset.Y);
        DrawWorld(g);
        DrawActionBackground(g);
        DrawItems(g);
        DrawEnemies(g);
        DrawProjectiles(g);
        DrawPlayer(g);
        DrawActionForeground(g);
        g.Restore(saved);
        DrawHud(g);
        if (state == GameState.Playing) DrawActionHud(g);
        if (state == GameState.Shop) DrawShop(g);
        else if (state == GameState.Dead) DrawOverlay(g, "GAME OVER", $"Волна {wave}  |  Счёт: {score}", "R — начать заново");
        else if (state == GameState.Paused) DrawOverlay(g, "ПАУЗА", $"Волна {wave}", "P / Esc — продолжить");
    }

    private void DrawWorld(Graphics g)
    {
        using Pen grid = new Pen(Color.FromArgb(36, 44, 55));
        for (float x = MathF.Floor(camera.X / 50) * 50; x <= Math.Min(worldWidth, camera.X + ClientSize.Width); x += 50)
            g.DrawLine(grid, x, camera.Y, x, Math.Min(worldHeight, camera.Y + ViewHeight));
        for (float y = MathF.Floor(camera.Y / 50) * 50; y <= Math.Min(worldHeight, camera.Y + ViewHeight); y += 50)
            g.DrawLine(grid, camera.X, y, Math.Min(worldWidth, camera.X + ClientSize.Width), y);
        using Pen border = new Pen(Color.FromArgb(90, 112, 137), 5);
        g.DrawRectangle(border, 0, 0, worldWidth, worldHeight);
    }

    private static void Circle(Graphics g, Brush brush, Vector2 p, float radius)
    {
        g.FillEllipse(brush, p.X - radius, p.Y - radius, 2 * radius, 2 * radius);
    }

    private static void Line(Graphics g, Pen pen, Vector2 a, Vector2 b)
    {
        g.DrawLine(pen, a.X, a.Y, b.X, b.Y);
    }

    private void DrawPlayer(Graphics g)
    {
        using Pen aimPen = new Pen(Color.FromArgb(65, 0, 255, 255), 1) { DashStyle = DashStyle.Dash };
        if (MouseInArena && state == GameState.Playing) Line(g, aimPen, player, MouseWorld());
        using Pen gun = new Pen(Current.Color, selected == 2 ? 11 : 8) { EndCap = LineCap.Round };
        Vector2 gunDir = new Vector2(MathF.Cos(MathF.Atan2(aim.Y, aim.X) + recoil), MathF.Sin(MathF.Atan2(aim.Y, aim.X) + recoil));
        Vector2 muzzle = player + gunDir * ((selected == 0 ? 28 : 36) - (muzzleTime > 0 ? 5 : 0));
        Line(g, gun, player, muzzle);
        if (muzzleTime > 0 && effectsEnabled)
        {
            using SolidBrush flash = new SolidBrush(Color.FromArgb(190, Current.Color));
            Circle(g, flash, muzzle + gunDir * 8, 9 + muzzleTime * 80);
            Circle(g, Brushes.White, muzzle + gunDir * 6, 4);
        }
        if (armor > 0)
        {
            using Pen shield = new Pen(Color.FromArgb(150, 70, 180, 255), 3);
            g.DrawEllipse(shield, player.X - 23, player.Y - 23, 46, 46);
        }
        Circle(g, hurtTimer > 0 && (int)(hurtTimer * 30) % 2 == 0 ? Brushes.White : Brushes.DodgerBlue, player, PlayerRadius);
        g.DrawEllipse(Pens.White, player.X - PlayerRadius, player.Y - PlayerRadius, 36, 36);
        Circle(g, Brushes.Cyan, player + aim * 7, 5);
        if (reloadTimer > 0)
        {
            using Pen reload = new Pen(Color.Gold, 3);
            g.DrawArc(reload, player.X - 26, player.Y - 26, 52, 52, -90, 360 * Math.Clamp(1 - reloadTimer / reloadDuration, 0, 1));
        }
    }

    private void DrawEnemies(Graphics g)
    {
        using Pen gun = new Pen(Color.DarkGray, 7) { EndCap = LineCap.Round };
        foreach (Enemy en in enemies)
        {
            Vector2 dir = en.Telegraph > 0 ? en.LockedAim : Unit(player - en.Position);
            Line(g, gun, en.Position, en.Position + dir * (en.Radius + 10));
            Color color = en.Type switch
            {
                EnemyType.Striker => Color.DarkOrange,
                EnemyType.Sniper => Color.MediumPurple,
                EnemyType.Tank => Color.SlateGray,
                EnemyType.Flanker => Color.Turquoise,
                EnemyType.Mechanic => Color.LimeGreen,
                EnemyType.Boss => BossColor,
                _ => Color.Crimson
            };
            using SolidBrush body = new SolidBrush(en.Flash > 0 ? Color.White : color);
            Circle(g, body, en.Position, en.Radius);
            using Pen outline = new Pen(en.DodgeTime > 0 ? Color.White : color == Color.Crimson ? Color.Salmon : Color.LightGray, 2);
            g.DrawEllipse(outline, en.Position.X - en.Radius, en.Position.Y - en.Radius, en.Radius * 2, en.Radius * 2);
            DrawEnemyInsignia(g, en);
            Circle(g, Brushes.Gold, en.Position + dir * 4, 4);
            float barWidth = en.Radius * 2;
            float x = en.Position.X - en.Radius, y = en.Position.Y - en.Radius - 10;
            g.FillRectangle(Brushes.DarkRed, x, y, barWidth, 4);
            g.FillRectangle(Brushes.LimeGreen, x, y, barWidth * Math.Max(0, en.Health / en.MaxHealth), 4);
        }
    }

    private void DrawProjectiles(Graphics g)
    {
        foreach (Projectile p in playerBullets)
        {
            using Pen pen = new Pen(p.Color, p.Radius * 1.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            if (effectsEnabled)
            {
                using Pen glow = new Pen(Color.FromArgb(45, p.Color), p.Radius * 4) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                Line(g, glow, p.Position, p.Position - Unit(p.Velocity) * 25);
            }
            Line(g, pen, p.Position, p.Position - Unit(p.Velocity) * 14);
        }
        foreach (Projectile p in enemyBullets)
        {
            using SolidBrush shell = new SolidBrush(p.Color);
            Circle(g, shell, p.Position, p.Radius);
            Circle(g, Brushes.Gold, p.Position, p.Radius * .45f);
        }
    }

    private void DrawItems(Graphics g)
    {
        foreach (Pickup item in items)
        {
            float x = item.Position.X, y = item.Position.Y;
            if (item.Type == ItemType.Ammo)
            {
                g.FillRectangle(Brushes.DarkGreen, x - 13, y - 11, 26, 22);
                g.DrawRectangle(Pens.LightGreen, x - 13, y - 11, 26, 22);
                for (int i = -1; i <= 1; i++) g.FillRectangle(Brushes.Gold, x + i * 7 - 2, y - 7, 4, 14);
            }
            else if (item.Type == ItemType.Medkit)
            {
                g.FillRectangle(Brushes.White, x - 12, y - 12, 24, 24);
                g.FillRectangle(Brushes.Crimson, x - 8, y - 3, 16, 6);
                g.FillRectangle(Brushes.Crimson, x - 3, y - 8, 6, 16);
            }
            else
            {
                PointF[] shield = { new PointF(x - 12, y - 10), new PointF(x + 12, y - 10), new PointF(x + 9, y + 5), new PointF(x, y + 14), new PointF(x - 9, y + 5) };
                g.FillPolygon(Brushes.SteelBlue, shield); g.DrawPolygon(Pens.LightBlue, shield);
            }
        }
    }

    private static void Bar(Graphics g, float x, float y, float width, float height, float fraction, Brush color)
    {
        g.FillRectangle(Brushes.DarkSlateGray, x, y, width, height);
        g.FillRectangle(color, x, y, width * Math.Clamp(fraction, 0, 1), height);
    }

    private void DrawHud(Graphics g)
    {
        using Font font = new Font("Segoe UI", 11, FontStyle.Bold);
        using Font small = new Font("Segoe UI", 9);
        using SolidBrush panel = new SolidBrush(Color.FromArgb(15, 19, 26));
        g.FillRectangle(panel, 0, 0, ClientSize.Width, HudHeight);
        g.DrawString($"HP {health}/{maxHealth}", font, Brushes.White, 14, 8);
        Bar(g, 14, 29, 180, 9, (float)health / maxHealth, health <= maxHealth * .3f ? Brushes.Crimson : Brushes.LimeGreen);
        g.DrawString($"Броня {armor}/{MaxArmor}", small, Brushes.LightBlue, 14, 43);
        Bar(g, 14, 61, 180, 7, (float)armor / MaxArmor, Brushes.DodgerBlue);
        g.DrawString(bossFightStarted ? $"ВОЛНА {wave}  •  БОСС" : $"ВОЛНА {wave}  •  {killedThisWave}/{waveTotal}", font, Brushes.White, 218, 8);
        g.DrawString($"Score: {score}   Credits: {credits}", font, Brushes.Gold, 218, 30);
        g.DrawString($"Арена: {worldWidth:0} × {worldHeight:0}", small, Brushes.LightGray, 218, 52);
        g.DrawString($"{Current.Name}: {Current.Magazine}/{Current.Reserve}", font, Current.Magazine == 0 ? Brushes.OrangeRed : Brushes.Cyan, 540, 8);
        if (reloadTimer > 0)
        {
            g.DrawString("ПЕРЕЗАРЯДКА", small, Brushes.Gold, 540, 31);
            Bar(g, 540, 49, 175, 6, 1 - reloadTimer / reloadDuration, Brushes.Gold);
        }
        else if (Current.Magazine == 0) g.DrawString(Current.Reserve > 0 ? "R — перезарядить" : "НЕТ ПАТРОНОВ", small, Brushes.OrangeRed, 540, 31);
        for (int i = 0; i < weapons.Length; i++)
        {
            Rectangle slot = new Rectangle(540 + i * 42, 63, 37, 22);
            g.FillRectangle(i == selected ? Brushes.DarkCyan : Brushes.DarkSlateGray, slot);
            g.DrawString(weapons[i].Owned ? (i + 1).ToString() : "—", small, weapons[i].Owned ? Brushes.White : Brushes.Gray, slot.X + 11, slot.Y + 2);
        }
        DrawMinimap(g);
        if (messageTimer > 0 && state == GameState.Playing)
        {
            using Font msg = new Font("Segoe UI", 12, FontStyle.Bold);
            CenterText(g, message, msg, Brushes.White, new RectangleF(0, HudHeight + 10, ClientSize.Width, 30));
        }
    }

    private void DrawMinimap(Graphics g)
    {
        RectangleF map = new RectangleF(840, 7, 144, 77);
        g.FillRectangle(Brushes.Black, map);
        g.DrawRectangle(Pens.DimGray, map.X, map.Y, map.Width, map.Height);
        Vector2 ToMap(Vector2 p) => new Vector2(map.X + p.X / worldWidth * map.Width, map.Y + p.Y / worldHeight * map.Height);
        g.DrawRectangle(Pens.Gray, map.X + camera.X / worldWidth * map.Width, map.Y + camera.Y / worldHeight * map.Height,
            Math.Min(map.Width, ClientSize.Width / worldWidth * map.Width), Math.Min(map.Height, ViewHeight / worldHeight * map.Height));
        foreach (Pickup item in items) Circle(g, item.Type == ItemType.Medkit ? Brushes.White : item.Type == ItemType.Ammo ? Brushes.Gold : Brushes.LightBlue, ToMap(item.Position), 1.6f);
        foreach (Enemy en in enemies) Circle(g, en.Type == EnemyType.Boss ? Brushes.Gold : Brushes.OrangeRed, ToMap(en.Position), en.Type == EnemyType.Boss ? 4 : 2);
        Circle(g, Brushes.Cyan, ToMap(player), 3);
    }

    private static void CenterText(Graphics g, string text, Font font, Brush brush, RectangleF rect)
    {
        using StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString(text, font, brush, rect, sf);
    }

    private void DrawShop(Graphics g)
    {
        using SolidBrush backdrop = new SolidBrush(Color.FromArgb(247, 17, 22, 30));
        g.FillRectangle(backdrop, ClientRectangle);
        using Font title = new Font("Segoe UI", 24, FontStyle.Bold);
        using Font font = new Font("Segoe UI", 11, FontStyle.Bold);
        using Font small = new Font("Segoe UI", 10);
        g.DrawString("МАГАЗИН / МЕЖДУ ВОЛНАМИ", title, Brushes.White, 34, 20);
        g.DrawString($"Волна {wave} пройдена    •    Score: {score}    •    Credits: {credits}", font, Brushes.Gold, 36, 66);
        g.DrawString("ОРУЖИЕ", font, Brushes.LightGray, 34, 106);
        g.DrawString("ПРОКАЧКА И СНАРЯЖЕНИЕ", font, Brushes.LightGray, 514, 106);
        for (int i = 0; i < weapons.Length; i++)
        {
            Weapon w = weapons[i];
            bool unlocked = score >= w.UnlockScore;
            bool enabled = w.Owned || (unlocked && credits >= w.Price);
            string action = w.Owned ? (selected == i ? "ВЫБРАНО" : "ВЫБРАТЬ") : !unlocked ? $"Score {w.UnlockScore}" : $"{w.Price} CR";
            string sub = $"Магазин {w.Capacity} • Урон {w.Damage}" + (w.Pellets > 1 ? $" × {w.Pellets}" : "") + $" • Запас {w.MaxReserve}";
            DrawShopRow(g, ShopWeaponRect(i), w.Name, sub, action, enabled, font, small);
        }
        DrawShopRow(g, ShopUpgradeRect(0), "Боеприпасы", "Пополнить все запасы до максимума", "100 CR", credits >= 100, font, small);
        DrawShopRow(g, ShopUpgradeRect(1), "Аптечка", $"+50 HP • сейчас {health}/{maxHealth}", "90 CR", credits >= 90 && health < maxHealth, font, small);
        DrawShopRow(g, ShopUpgradeRect(2), "Броня", $"+50 брони • сейчас {armor}/100", "120 CR", credits >= 120 && armor < MaxArmor, font, small);
        DrawShopRow(g, ShopUpgradeRect(3), $"Урон — ур. {damageLevel}/15", "+18% базового урона за уровень", damageLevel >= 15 ? "MAX" : $"{DamagePrice} CR", damageLevel < 15 && credits >= DamagePrice, font, small);
        DrawShopRow(g, ShopUpgradeRect(4), $"Скорость — ур. {speedLevel}/10", "+20 пикселей/с за уровень", speedLevel >= 10 ? "MAX" : $"{SpeedPrice} CR", speedLevel < 10 && credits >= SpeedPrice, font, small);
        DrawShopRow(g, ShopUpgradeRect(5), $"Здоровье — ур. {healthLevel}/10", "+20 к максимуму и текущему HP", healthLevel >= 10 ? "MAX" : $"{HealthPrice} CR", healthLevel < 10 && credits >= HealthPrice, font, small);
        DrawShopRow(g, ShopUpgradeRect(6), $"Защита — ур. {armorLevel}/5", "+5 процентных пунктов поглощения", armorLevel >= 5 ? "MAX" : $"{ArmorPrice} CR", armorLevel < 5 && credits >= ArmorPrice, font, small);
        DrawShopRow(g, new Rectangle(34, 458, 452, 56), $"Критический удар — ур. {criticalLevel}/5", "+3.5 п.п. к шансу критического удара", criticalLevel >= 5 ? "MAX" : $"{220 + criticalLevel * 120} CR", criticalLevel < 5 && credits >= 220 + criticalLevel * 120, font, small);
        DrawShopRow(g, new Rectangle(34, 520, 452, 48), $"Рывок — ур. {dashLevel}/4", "-0.3 с к восстановлению рывка", dashLevel >= 4 ? "MAX" : $"{200 + dashLevel * 110} CR", dashLevel < 4 && credits >= 200 + dashLevel * 110, font, small);
        g.DrawString("Покупки — щелчок мышью", small, Brushes.LightGray, 514, 520);
        if (messageTimer > 0) CenterText(g, message, font, Brushes.Gold, new RectangleF(0, 568, ClientSize.Width, 30));
        g.FillRectangle(Brushes.DarkCyan, NextWaveRect);
        g.DrawRectangle(Pens.Cyan, NextWaveRect);
        CenterText(g, $"НАЧАТЬ ВОЛНУ {wave + 1}  [Enter]", font, Brushes.White, NextWaveRect);
    }

    private static void DrawShopRow(Graphics g, Rectangle rect, string title, string sub, string action, bool enabled, Font font, Font small)
    {
        using SolidBrush fill = new SolidBrush(enabled ? Color.FromArgb(36, 51, 65) : Color.FromArgb(29, 34, 42));
        g.FillRectangle(fill, rect);
        g.DrawRectangle(enabled ? Pens.SlateGray : Pens.DimGray, rect);
        g.DrawString(title, font, enabled ? Brushes.White : Brushes.Silver, rect.X + 10, rect.Y + 3);
        g.DrawString(sub, small, Brushes.LightGray, rect.X + 10, rect.Y + 25);
        using StringFormat sf = new StringFormat { Alignment = StringAlignment.Far };
        g.DrawString(action, font, enabled ? Brushes.Cyan : Brushes.Gray, new RectangleF(rect.X + 310, rect.Y + 5, rect.Width - 320, 24), sf);
    }

    private void DrawOverlay(Graphics g, string title, string subtitle, string help)
    {
        using SolidBrush overlay = new SolidBrush(Color.FromArgb(215, 0, 0, 0));
        g.FillRectangle(overlay, ClientRectangle);
        using Font big = new Font("Segoe UI", 36, FontStyle.Bold);
        using Font font = new Font("Segoe UI", 16);
        CenterText(g, title, big, state == GameState.Dead ? Brushes.Crimson : Brushes.White, new RectangleF(0, 210, ClientSize.Width, 80));
        CenterText(g, subtitle, font, Brushes.White, new RectangleF(0, 300, ClientSize.Width, 40));
        CenterText(g, help, font, Brushes.LightGray, new RectangleF(0, 350, ClientSize.Width, 40));
    }

    // WinForms по умолчанию может считать стрелки и Enter клавишами навигации.
    protected override bool IsInputKey(Keys keyData)
    {
        Keys key = keyData & Keys.KeyCode;
        if (key == Keys.Up || key == Keys.Down || key == Keys.Left ||
            key == Keys.Right || key == Keys.Enter || key == Keys.Escape)
            return true;
        return base.IsInputKey(keyData);
    }

    protected override void OnDeactivate(EventArgs e)
    {
        ClearInput();
        if (state == GameState.Playing)
        {
            state = GameState.Paused;
            Cursor = Cursors.Default;
        }
        base.OnDeactivate(e);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        timer.Stop(); timer.Dispose(); clock.Stop();
        base.OnFormClosed(e);
    }
}
