using System.Collections.Generic;

namespace SnowEffect
{
    /// <summary>树上的礼物盒：会在彩灯下轻轻摇晃，点击拆开。</summary>
    public sealed class TreeGift
    {
        public int Id;
        public int Tier;
        public int Side;          // -1 左枝，+1 右枝
        public int ColorIndex;
        public bool Unwrapped;
        public double UnwrapAge;
        public double Swing;
        public double Scale = 1.0;
    }

    public sealed class ChristmasTree
    {
        public double BaseX;
        public double BaseY;
        public double Height;
        public double Growth = 0.42;
        public double TargetGrowth = 1.0;
        public double Phase;
        public double Shake;
        public int Layout;        // 0 大云杉，1 小云杉，2 金松
        public List<TreeGift> Gifts = new List<TreeGift>();
    }

    public sealed class GarlandBulb
    {
        public double X, Y;
        public double SwayPhase;
        public double TwinklePhase;
        public double Size;
        public int ColorIndex;
        public int Swag;
    }

    public sealed class SnowBuddy
    {
        public int Id;
        public int Kind;          // 0 小狗 1 企鹅 2 驯鹿 3 姜饼人 4 北极熊 5 小精灵
        public double X, Y;
        public double VX, VY;
        public double Scale = 1.0;
        public double TargetX;
        public int Facing = 1;
        public int State;         // 0 漫步 1 张望 2 庆祝 3 拖拽 4 空中 5 吸附窗壁攀爬 6 窗顶散步 7 走向蝴蝶结云梯 8 爬云梯 9 云梯顶撒花
        public double StateTimer;
        public double WalkPhase;
        public double Hop;
        public double ReactionTimer;
        public int ReactionKind;
        public double ThrowTimer;
        public double ThrowCooldown;
        public double NextAction;
        public bool Parachute;
        public double ParachuteOpen;
        public bool Dragged;
        public double DragTargetX, DragTargetY;
        public double DragOffsetX, DragOffsetY;
        public double DragSpin;
        public double BodyLean;
        public double ClimbPhase;
        public int LadderDir = 1;
        public int ClimbDir = 1;
        public System.IntPtr WallHwnd;
        public int WallSide;      // -1 贴在窗口左壁，+1 贴在右壁
        public double WallTargetY;
        public double WallTopY;
        public double LadderX;
        public double LadderTopY;
        public double LadderSide;
        public double FallStartY;
        public double Blink;
        public double LastStepX;
        public double GiftHeldTimer;
        public int SnowBallsThrown;
        public double LandingSquash;
    }

    public sealed class SnowBall
    {
        public double X, Y, VX, VY;
        public double R = 7.0;
        public double Angle;
        public bool Held;
        public bool Grounded;
        public double Trauma;
        public double Seed;
        public double Life;
        public double GrowFlash;
        public double DragOffsetX, DragOffsetY;
    }

    public sealed class SnowMan
    {
        public double X, BaseY;
        public double Size;
        public double Phase;
        public double Wobble;
        public double Born;
        public double Fade = 1.0;
        public int ScarfIndex;
        public bool TipHat;
        public double Hop;
        public bool Dying;
        public double DieAge;
    }

    public sealed class DroppedGift
    {
        public double X, Y, VX, VY;
        public double Rot, RotV;
        public int ColorIndex;
        public double Age;
        public bool Rest;
        public bool Opened;
        public double OpenAge;
        public double RestY;
        public double Scale = 1.0;
    }

    public sealed class FxParticle
    {
        public double X, Y, VX, VY;
        public double Life, MaxLife;
        public double Size;
        public int Kind;          // 0 雪雾 1 闪光 2 彩纸 3 音符/爱心 4 烟圈 5 冰晶碎屑 6 礼物星屑
        public double Rot, RotV;
        public int StarKind;
        public int ColorIndex;
        public double Gravity;
        public double Drag;
        public double AgeMeaningful;
        public double TrailSeed;
    }

    public sealed class SnowballShot
    {
        public double X, Y, VX, VY;
        public double R, Age, Spin;
        public int Kind;          // 0 伙伴掷出的雪弹 1 大炮雪珠 2 鼠标右键
        public double TrailTimer;
        public bool Popped;
        public double Seed;
    }

    public sealed class ToyCannon
    {
        public double X, Y;
        public int Facing = 1;
        public double Angle = -0.95;
        public double Recoil;
        public int ShotsLeft;
        public double Cooldown;
        public double Life;
        public int OwnerId;
        public int Style;
        public double WheelAngle;
        public double Scale = 1.0;
    }

    public sealed class Footprint
    {
        public double X, Y, Born, Rot;
        public int Side;
    }

    public sealed class FireworkBurst
    {
        public double X, Y, Age, Life, Hue, Radius, Seed;
        public int Shape;         // 0 菊花 1 双环 2 垂柳 3 雪花
        public int ColorCount;
        public double Delay;
    }

    public sealed class WishingStar
    {
        public double X, Y, VX, VY, Age, Life, Size, Phase;
    }

    public sealed class ToastNote
    {
        public string Title;
        public string Sub;
        public double Age;
        public double Life = 3.6;
        public int Icon;
    }

    public sealed class SnowPlow
    {
        public bool Active;
        public double X;
        public int Dir = 1;
        public double Age;
        public double Speed = 160;
        public double DistanceTotal;
        public int Style;
        public double WheelAngle;
        public double Bob;
        public double Cleared;
        public bool Leaving;
        public double BladeTilt;
        public double StartX;
    }

    public sealed class SleighState
    {
        public bool Active;
        public double Age;
        public double Duration = 9.6;
        public int Dropped;
        public double StartOffset;
        public int Direction = 1;
        public double JingleTimer;
        public bool Announce;
    }
}
