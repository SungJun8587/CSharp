//***************************************************************************
// PetFollow.cs : 영웅을 따라다니는 판다 펫의 움직임(UI/GL 비의존). 서버는 판다의 위치를 정하지 않는다: 위치는 클라이언트가 영웅을 따라가며 계산하고,
//   서버는 장착 정보(ZcPetNotify)와 공격 이벤트(ZcPetAttackNotify)만 알린다. 이 클래스가 그 둘을 받아 매 프레임 자리와 자세(PetLook)를 낸다.
//   - 따라가기: 영웅 뒤옆(FollowDist) 자리를 향해 뒤뚱뒤뚱 달린다. 가까우면 멈춰 영웅을 보며 두리번. 너무 멀어지면(순간이동/부활) 자리로 바로 옮긴다.
//   - 공격 장면: 웅크렸다가 -> 대상 쪽으로 굴러가 -> 쿵 부딪히고(찌그러짐) -> 튕겨 나와 -> 어질어질 -> 따라가기로 돌아온다. 장면 길이는 거리에 맞춘다(최대 AttackMaxMs).
//   - 예외: NaN/무한대 입력은 무시, 시간이 거꾸로 가거나 크게 건너뛰어도 안전, 너무 먼 대상/죽은 영웅/아직 자리가 없을 때의 공격은 무시한다.
//   자세는 상태 + 시간의 함수라 GL 없이 테스트할 수 있다. 그리는 쪽(App)이 PetLook 을 판다 메시의 몸/머리 행렬로 바꾼다.
//***************************************************************************
using System;

namespace GameViewer.Core.Logic
{
    /// <summary>판다 한 마리의 한 순간 모습. X/Y 는 서버와 같은 평면 좌표(월드 단위).</summary>
    /// <summary>공격 장면의 단계. None 이면 장면이 아니다.</summary>
    public enum PetPhase : byte { None = 0, Windup = 1, Roll = 2, Bump = 3, Recoil = 4, Dizzy = 5 }

    public struct PetLook
    {
        public float X, Y, Yaw;                         // 자리와 바라보는 방향(atan2(dx, dy): 영웅의 yaw 와 같은 규칙)
        public float Pitch, Roll, Squash, Hop;          // 몸: 앞으로 굴림(rad), 옆 기울임(rad), 찌그러짐(0..), 뜀(월드 단위)
        public float Nod, HeadYaw, HeadTilt;            // 머리: 끄덕임(+ = 숙임), 두리번, 갸웃(rad)
        public bool Rolling;                            // 공격으로 굴러가는 중(그림자/먼지 연출용)
        public bool Moving;                             // 따라가며 뛰는 중
        public float Quad;                              // 네 발로 걷는 정도(0..1)
        public float Waddle;                            // 엉덩이로 걷는 정도(0..1). Quad + Waddle <= 1, 둘 다 0 이면 앉은 자세
        public float Gait;                              // 걸음 위상(rad): 걸은 거리에 비례, PetLimbs.Angles 가 팔다리 각도로 바꾼다
        // 공격 장면 연출용(장면이 아니면 Phase = None, 나머지는 0)
        public PetPhase Phase;                          // 지금 단계
        public float PhaseT;                            // 그 단계 안의 진행(0..1)
        public float SceneMs;                           // 장면이 시작한 뒤 흐른 시간(ms)
        public float ImpactMs;                          // 부딪힌 순간 이후 흐른 시간(ms). 부딪히기 전에는 음수
        public float Speed;                             // 구르는 속도(0..1, 구간 가운데가 가장 빠르다)
        public float FromX, FromY;                      // 굴러 출발한 자리
        public float TargetX, TargetY;                  // 부딪힌 대상의 중심(충격 지점)
        public float DirX, DirY;                        // 구르는 방향(단위 벡터)
    }

    /// <summary>판다 펫을 어디서 보여 주는지와 모습 규칙.</summary>
    public static class PetView
    {
        /// <summary>단계별 강조색(ARGB). 창의 테두리, 경험치 막대, 빛에 쓴다.</summary>
        public static int AccentOf(int tier)
        {
            switch (tier) { case 1: return unchecked((int)0xFFDCE4F2); case 2: return unchecked((int)0xFF7FC8A0); case 3: return unchecked((int)0xFF6AA8F0); case 4: return unchecked((int)0xFFB48CF0); case 5: return unchecked((int)0xFFF2C94C); default: return unchecked((int)0xFFDCE4F2); }
        }

        /// <summary>펫을 그리는 존. 모든 존에서 보여 준다(서버도 존과 상관없이 펫 정보를 보낸다).</summary>
        public static bool ShownIn(uint zoneId) { return true; }

        public const float Height = 2.2f;               // 판다 몸 높이(월드 m): 영웅(모델 높이 3.2~4.1)의 절반 가까이. 눈에 띄되 영웅을 가리지 않는 크기

        /// <summary>단계별 털 색 배율(기본 흑백 판다에 곱한다). 단계 1 은 원래 색. 범위를 벗어난 단계는 원래 색.</summary>
        public static void TintOf(int tier, out float r, out float g, out float b)
        {
            switch (tier)
            {
                case 2: r = 0.78f; g = 1.10f; b = 0.76f; break;      // 초록 빛
                case 3: r = 0.72f; g = 0.88f; b = 1.18f; break;      // 푸른 빛
                case 4: r = 1.02f; g = 0.82f; b = 1.22f; break;      // 보라 빛
                case 5: r = 1.30f; g = 1.06f; b = 0.50f; break;      // 금빛
                default: r = 1f; g = 1f; b = 1f; break;
            }
        }
    }

    public sealed class PetFollow
    {
        public const float FollowDist = 3.97f;           // 영웅 뒤로 떨어져 서는 거리
        public const float SideOffset = 1.77f;           // 영웅 옆(오른쪽)으로 비켜 서는 거리: 영웅 몸에 가리지 않게
        public const float StopDist = 0.76f;            // 자리에 이만큼 가까우면 멈춘다
        public const float ClearX = 2.2f;               // 영웅 몸에 가려지지 않으려면 화면 가로로 이만큼 떨어진다(영웅 반폭 약 1.0 + 판다 반폭 약 1.0 + 여유; 무기를 든 팔 포함)
        public const float HideDepth = 4.3f;            // 영웅이 가리는 세로 구간: 영웅 발 위로 이 높이까지(영웅 키 3.2~4.1 중 가장 큰 값 + 여유). 판다가 이 안쪽 '뒤'에 서면 가려진다
        public const float StartDist = 1.83f;            // 멈춘 뒤 이만큼 멀어져야 다시 걷는다(떨림 방지)
        public const float SnapDist = 18f;              // 이보다 멀어지면 달려오지 않고 자리로 옮긴다(순간이동/부활)
        public const float MinRun = 4.5f, MaxRun = 16f; // 따라갈 때 속도 범위(월드 단위/초)
        public const float WobbleHz = 2.6f;             // 뒤뚱거림 횟수(초당)
        public const float QuadPitch = 1.40f;           // 따라가며 걸을 때 몸을 앞으로 숙이는 각도(rad, 약 80도): 등이 땅과 나란한 네 발 자세
        public const float QuadNod = -1.10f;            // 몸을 숙인 만큼 고개를 들어 앞을 본다(끄덕임 음수 = 듦)
        public const float WaddlePitch = 0.25f, WaddleNod = -0.10f;    // 엉덩이로 걸을 때: 몸을 거의 세운 채 고개를 살짝 들고 아장아장
        public const float QuadInSec = 0.18f, QuadOutSec = 0.30f, StyleSec = 0.30f;      // 앉은 자세 -> 네 발 자세 / 네 발 -> 앉은 자세로 바뀌는 데 걸리는 시간

        public const float AttackRollSpeed = 14f;       // 대상으로 구르는 속도
        public const float AttackMaxMs = 1000f;         // 구르는 구간의 최대 길이(멀어도 이 안에 닿는다)
        public const float AttackMaxRange = 40f;        // 이보다 먼 대상은 장면을 만들지 않는다
        public const float WindupMs = 220f, BumpMs = 240f, RecoilMs = 300f, DizzyMs = 420f;
        public const float RollRadius = 1.37f;          // 몸이 구르는 반지름(미끄러지지 않게 이동 거리 / 반지름 = 회전각)
        public const float BumpGap = 1.83f;              // 대상 중심에서 이만큼 앞에서 부딪힌다
        public const float RecoilDist = 1.22f;          // 부딪힌 뒤 튕겨 나오는 거리

        const float TwoPi = 6.2831853f, Pi = 3.1415927f;

        private bool _active;
        private long _last;
        private float _x, _y, _yaw, _afx, _afy = 1f;    // 자리, 바라봄, 부드럽게 따라가는 영웅 방향
        private bool _moving;
        private float _walk;                             // 걸은 거리(걸음 위상)
        private float _quad;                             // 걷는 정도(0 = 앉은 자세, 1 = 걷는 자세)
        private float _style;                            // 걷는 방식(0 = 네 발, 1 = 엉덩이로). 걷는 정도와 곱해 Quad/Waddle 이 된다
        private bool _scoot;                             // 지금 정한 걷는 방식이 엉덩이로 걷기인가
        private float _modeT;                            // 지금 방식으로 걸은 시간(초)
        private int _modeN;                              // 방식을 바꾼 횟수(다음에 얼마나 오래 걸을지 정하는 데 쓴다)
        private float _ph;                               // 걸음 위상(rad): 걸은 거리 / 한 걸음 거리 x 2 pi, 방식마다 한 걸음 거리가 다르다
        private bool _dead;
        private float _hx, _hy;                          // 마지막으로 받은 영웅 자리
        private float _side = 1f;                        // 영웅 가림을 피할 때 서는 쪽(+1 오른쪽, -1 왼쪽)

        // 공격 장면
        private bool _atk;
        private long _atkStart;
        private float _fromX, _fromY, _toX, _toY, _dirX, _dirY, _rollMs, _total, _yawAtk;

        /// <summary>한 번이라도 Update 를 받아 자리가 있는지.</summary>
        public bool Active { get { return _active; } }
        public bool Attacking { get { return _atk; } }
        public float X { get { return _x; } }
        public float Y { get { return _y; } }

        public PetLook Look { get; private set; }

        /// <summary>펫이 없어졌다(해제/존 이동). 다시 Update 를 받으면 영웅 곁에서 새로 시작한다.</summary>
        public void Reset()
        {
            _active = false; _atk = false; _moving = false; _walk = 0f; _quad = 0f; _style = 0f; _scoot = false; _modeT = 0f; Look = default(PetLook);
        }

        static bool Finite(float v) { return !float.IsNaN(v) && !float.IsInfinity(v); }
        static float Sm(float x) { x = x < 0f ? 0f : x > 1f ? 1f : x; return x * x * (3f - 2f * x); }
        static float Env(float f) { return Sm(f / 0.25f) * (1f - Sm((f - 0.75f) / 0.25f)); }

        static float TurnTo(float cur, float tgt, float maxStep)
        {
            float d = tgt - cur;
            while (d > Pi) d -= TwoPi; while (d < -Pi) d += TwoPi;
            return Math.Abs(d) <= maxStep ? tgt : cur + (d > 0f ? maxStep : -maxStep);
        }

        /// <summary>
        /// 영웅의 지금 상태로 판다를 한 프레임 갱신한다. (hfx, hfy) 는 영웅이 바라보는 방향(길이 0 이어도 된다), heroSpeed 는 영웅이 지금 걷는 속도(서 있으면 0).
        /// 잘못된 값(NaN/무한대)이 들어오면 이번 프레임은 건너뛴다.
        /// </summary>
        public void Update(long now, float hx, float hy, float hfx, float hfy, float heroSpeed, bool heroDead)
        {
            if (!Finite(hx) || !Finite(hy) || !Finite(hfx) || !Finite(hfy) || !Finite(heroSpeed)) return;
            _hx = hx; _hy = hy; _dead = heroDead;

            float fl = (float)Math.Sqrt(hfx * hfx + hfy * hfy);
            float dt = 0f;
            if (_active) { dt = (now - _last) / 1000f; if (dt < 0f) dt = 0f; else if (dt > 0.25f) dt = 0.25f; }
            _last = now;

            // 영웅 방향은 천천히 따라간다: 영웅이 휙 돌아도 판다 자리가 튀지 않게
            if (fl > 1e-3f)
            {
                float k = _active ? Math.Min(1f, 5f * dt) : 1f;
                _afx += (hfx / fl - _afx) * k; _afy += (hfy / fl - _afy) * k;
                float al = (float)Math.Sqrt(_afx * _afx + _afy * _afy);
                if (al > 1e-3f) { _afx /= al; _afy /= al; } else { _afx = hfx / fl; _afy = hfy / fl; }
            }

            float ax = hx - _afx * FollowDist + (-_afy) * SideOffset, ay = hy - _afy * FollowDist + _afx * SideOffset;       // 영웅 뒤, 오른쪽으로 조금
            ax += ClearShift(ax - hx, ay - hy, true);                                                                          // 카메라 쪽을 보고 있어 '뒤'가 영웅 몸 뒤라면 옆으로 비켜 선다

            if (!_active)
            {
                _active = true; _x = ax; _y = ay; _yaw = (float)Math.Atan2(_afx, _afy); _moving = false; _atk = false; _walk = 0f; _quad = 0f; _style = 0f; _scoot = false; _modeT = 0f;
            }

            float hdx = hx - _x, hdy = hy - _y;
            float far = (float)Math.Sqrt(hdx * hdx + hdy * hdy);
            if (far > SnapDist || (_atk && far > AttackMaxRange))
            {
                _x = ax; _y = ay; _atk = false; _moving = false; _quad = 0f; _style = 0f; _scoot = false; _modeT = 0f;        // 순간이동/부활: 달려오지 않고 곁으로
            }

            if (_atk) { StepAttack(now); return; }
            StepFollow(now, dt, ax, ay, heroSpeed);
        }

        /// <summary>
        /// 화면은 위에서 내려다보므로 영웅 '뒤'(화면 위쪽, 카메라에서 먼 쪽)에 있는 판다는 영웅 그림에 가려진다. (dx, dy) 는 영웅 발 기준 판다의 자리(dy &lt; 0 이 화면 위).
        /// 영웅이 가리는 구간(발 위 HideDepth)에서 가로 거리가 ClearX 보다 가까우면 가로 거리를 ClearX 까지 벌리는 이동량을 돌려준다.
        /// pad 는 구간 아래쪽(영웅 앞)으로 더 넓히는 폭이다(판다가 지나는 길을 비킬 때). 구간 가장자리에서 서서히 줄어 자리가 튀지 않고, 서는 쪽은 자연 자리의 쪽(거의 가운데면 마지막 쪽)을 따른다.
        /// </summary>
        float ClearShift(float dx, float dy, bool remember, float pad = 0f)
        {
            float side = Math.Abs(dx) >= 0.95f ? (dx > 0f ? 1f : -1f) : _side;
            if (remember && Math.Abs(dy) < 1e6f) _side = side;
            return Clearance(dx, dy, side, pad);
        }

        /// <summary>ClearShift 의 계산부(상태 없음): side(+1/-1) 쪽으로 가로 거리를 ClearX 까지 벌리는 이동량. 구간 밖이면 0.</summary>
        public static float Clearance(float dx, float dy, float side, float pad = 0f)
        {
            float up = -dy;                                          // 영웅 발에서 화면 위로 떨어진 거리
            float w = Math.Min(1f, (up + pad) / 0.8f) * Math.Min(1f, (HideDepth + 0.4f - up) / 0.8f);
            if (w <= 0f) return 0f;
            float want = side * Math.Max(ClearX, Math.Abs(dx));
            return (want - dx) * w;
        }

        void StepFollow(long now, float dt, float ax, float ay, float heroSpeed)
        {
            float dx = ax - _x, dy = ay - _y, d = (float)Math.Sqrt(dx * dx + dy * dy);
            bool heroWalking = heroSpeed > 0.1f;
            _moving = heroWalking ? true : (_moving ? d > StopDist : d > StartDist);      // 영웅이 걷는 동안은 멈췄다 뛰었다 하지 않고 같이 걷는다
            PetLook l = new PetLook();
            float t = now / 1000f;
            if (_moving && !_dead)
            {
                float speed = Math.Min(MaxRun, heroWalking ? heroSpeed + d * 3f : Math.Max(MinRun, d * 3f));      // 걷는 동안은 영웅 속도 + 벌어진 거리에 비례(자리에서 멀수록 빨리)
                float step = Math.Min(speed * dt, d);
                if (d > 1e-4f) { _x += dx / d * step; _y += dy / d * step; _yaw = TurnTo(_yaw, (float)Math.Atan2(dx, dy), 16f * dt); }
                _walk += step;
                _modeT += dt;                                                                    // 네 발로 한참 걷다가 잠깐 엉덩이로 걷고, 다시 네 발로: 길이는 매번 조금씩 다르다
                float hr = ((_modeN * 2654435761u) >> 8 & 0xFFFF) / 65535f, dur = _scoot ? 2.2f + 1.6f * hr : 5f + 4f * hr;
                if (_modeT > dur) { _scoot = !_scoot; _modeT = 0f; ++_modeN; }
                _ph += step / (_style > 0.5f ? PetLimbs.WaddleStrideLen : PetLimbs.StrideLen(speed)) * TwoPi;
                float ph = _ph, wob = (float)Math.Sin(ph);                                       // 몸의 흔들림도 발걸음에 맞춘다: 발과 몸이 따로 놀지 않게
                l.Roll = (0.07f + 0.06f * _style) * wob; l.Hop = (0.05f - 0.01f * _style) * Math.Abs(wob); l.Pitch = 0.06f; l.Nod = 0.05f * wob; l.Moving = true;
            }
            else
            {
                _moving = false; _scoot = false; _modeT = 0f;
                float tx = _hx - _x, ty = _hy - _y;
                if (tx * tx + ty * ty > 0.04f) _yaw = TurnTo(_yaw, (float)Math.Atan2(tx, ty), 6f * dt);       // 서 있을 때는 영웅을 본다
                if (_dead) { l.Nod = 0.30f; l.Roll = 0.03f * (float)Math.Sin(t * 1.2f); }
                else
                {
                    float c = t % 6f, e = Env(c / 6f);
                    l.HeadYaw = 0.45f * (float)Math.Sin(t * 0.9f) * (0.4f + 0.6f * e); l.Nod = 0.06f + 0.05f * (float)Math.Sin(t * 1.7f);
                    l.Roll = 0.05f * (float)Math.Sin(t * 1.1f); l.HeadTilt = 0.08f * (float)Math.Sin(t * 0.7f + 1f);
                    l.Squash = 0.01f * (1f + (float)Math.Sin(t * 2.2f));
                }
            }
            if (!_dead)
            {
                float push = ClearShift(_x - _hx, _y - _hy, false, 1.5f);    // 자리로 가는 길에 영웅 몸을 뚫고 지나가거나 뒤에 가려진 채 서지 않게, 영웅 발 근처부터 옆으로 민다(돌아서 간다)
                if (push != 0f) _x += push * Math.Min(1f, 8f * dt);
            }
            // 영웅이 걷는 동안은 네 발로(고개를 들고) 걷다가 가끔 엉덩이로 아장아장 걷고, 멈추거나 싸울 때는 엉덩이로 앉는다. 자세는 부드럽게 바뀐다.
            float qTarget = (_moving && !_dead) ? 1f : 0f;
            float qStep = dt / (qTarget > _quad ? QuadInSec : QuadOutSec);
            _quad = qTarget > _quad ? Math.Min(qTarget, _quad + qStep) : Math.Max(qTarget, _quad - qStep);
            float sTarget = _scoot ? 1f : 0f, sStep = dt / StyleSec;
            _style = sTarget > _style ? Math.Min(sTarget, _style + sStep) : Math.Max(sTarget, _style - sStep);
            float eq = Sm(_quad) * (1f - Sm(_style)), ew = Sm(_quad) * Sm(_style), still = 1f - eq - ew;
            if (eq > 0f || ew > 0f)
            {
                float gait = 0.04f * (float)Math.Sin(2f * _ph);                                  // 한 걸음마다 앞뒤로 출렁
                l.Pitch = l.Pitch * still + (QuadPitch + gait) * eq + WaddlePitch * ew;
                l.Nod = l.Nod * still + (QuadNod + 0.06f * (float)Math.Sin(2f * _ph + 1.2f)) * eq + WaddleNod * ew;       // 걸음마다 고개가 살짝 까딱
                l.HeadYaw = l.HeadYaw * still + 0.08f * (float)Math.Sin(_ph) * eq; l.HeadTilt *= still;      // 네 발로 걸을 때는 걸음에 맞춰 머리가 좌우로 살짝 흔들린다
                l.Squash += 0.012f * eq * (0.5f + 0.5f * (float)Math.Sin(2f * _ph + 0.6f));                // 한 걸음마다 몸이 살짝 눌렸다 펴진다
            }
            l.Quad = eq; l.Waddle = ew; l.Gait = _ph;
            l.X = _x; l.Y = _y; l.Yaw = _yaw;
            Look = l;
        }

        /// <summary>
        /// 몬스터 (tx, ty) 를 향한 공격 장면을 시작한다(서버의 ZcPetAttackNotify 를 받았을 때). 장면 중에 또 오면 지금 자리에서 다시 시작한다.
        /// 자리가 아직 없거나, 영웅이 죽었거나, 값이 잘못됐거나, 대상이 너무 멀면 장면을 만들지 않고 false.
        /// </summary>
        public bool OnAttack(long now, float tx, float ty)
        {
            if (!_active || _dead || !Finite(tx) || !Finite(ty)) return false;
            float dx = tx - _x, dy = ty - _y, d = (float)Math.Sqrt(dx * dx + dy * dy);
            if (d > AttackMaxRange) return false;
            float ux = d > 1e-4f ? dx / d : _afx, uy = d > 1e-4f ? dy / d : _afy;
            float run = Math.Max(0f, d - BumpGap);                       // 가까우면(대상 바로 옆) 제자리에서 부딪힌다
            _fromX = _x; _fromY = _y; _dirX = ux; _dirY = uy;
            _toX = _x + ux * run; _toY = _y + uy * run;
            _total = run;
            _rollMs = run <= 0f ? 0f : Math.Min(AttackMaxMs, Math.Max(180f, run / AttackRollSpeed * 1000f));
            _yawAtk = (float)Math.Atan2(ux, uy);
            _atk = true; _atkStart = now; _moving = false; _quad = 0f; _style = 0f; _scoot = false; _modeT = 0f;
            return true;
        }

        void StepAttack(long now)
        {
            float ms = now - _atkStart;
            if (ms < 0f) ms = 0f;
            float t1 = WindupMs, t2 = t1 + _rollMs, t3 = t2 + BumpMs, t4 = t3 + RecoilMs, t5 = t4 + DizzyMs;
            PetLook l = new PetLook(); l.Yaw = _yawAtk; _yaw = _yawAtk;
            l.SceneMs = ms; l.ImpactMs = ms - t2; l.FromX = _fromX; l.FromY = _fromY; l.DirX = _dirX; l.DirY = _dirY;
            l.TargetX = _toX + _dirX * BumpGap; l.TargetY = _toY + _dirY * BumpGap;
            float x = _fromX, y = _fromY;
            if (ms < t1)                                                  // 웅크리기: 뒤로 젖히며 납작해진다
            {
                float f = ms / WindupMs; l.Phase = PetPhase.Windup; l.PhaseT = f; l.Pitch = -0.28f * (float)Math.Sin(Pi * f); l.Squash = 0.10f * (float)Math.Sin(Pi * f); l.Nod = 0.12f * f;
            }
            else if (ms < t2)                                             // 구르기: 이동 거리 / 반지름 = 회전각이라 미끄러지지 않는다
            {
                float f = (ms - t1) / _rollMs, e = Sm(f);
                l.Phase = PetPhase.Roll; l.PhaseT = f; l.Speed = 4f * f * (1f - f);
                x = _fromX + (_toX - _fromX) * e; y = _fromY + (_toY - _fromY) * e;
                l.Pitch = _total * e / RollRadius; l.Hop = 0.305f * (float)Math.Sin(Pi * f); l.Rolling = true;
            }
            else if (ms < t3)                                             // 쿵: 찌그러지며 부딪힌다. 회전은 가장 가까운 정면으로 풀린다
            {
                float f = (ms - t2) / BumpMs; l.Phase = PetPhase.Bump; l.PhaseT = f; float r0 = (_total / RollRadius) % TwoPi; if (r0 > Pi) r0 -= TwoPi;
                x = _toX; y = _toY;
                l.Pitch = r0 * (1f - Sm(f / 0.5f)); l.Squash = 0.16f * (float)Math.Sin(Pi * Math.Min(f / 0.5f, 1f)); l.Nod = -0.12f * (float)Math.Sin(Pi * f);
            }
            else if (ms < t4)                                             // 튕겨 나온다
            {
                float f = (ms - t3) / RecoilMs, e = Sm(f); l.Phase = PetPhase.Recoil; l.PhaseT = f;
                x = _toX - _dirX * RecoilDist * e; y = _toY - _dirY * RecoilDist * e;
                l.Pitch = -0.30f * (float)Math.Sin(Pi * e); l.Hop = 0.21f * (float)Math.Sin(Pi * f); l.Nod = -0.10f * (float)Math.Sin(Pi * f);
            }
            else if (ms < t5)                                             // 어질어질
            {
                float f = (ms - t4) / DizzyMs, e = Env(f), s = (ms - t4) / 1000f; l.Phase = PetPhase.Dizzy; l.PhaseT = f;
                x = _toX - _dirX * RecoilDist; y = _toY - _dirY * RecoilDist;
                l.Roll = 0.17f * e * (float)Math.Sin(TwoPi * s / 0.45f); l.HeadYaw = 0.30f * e * (float)Math.Sin(TwoPi * s / 0.7f); l.Nod = 0.12f * e * (float)Math.Sin(TwoPi * s / 0.35f);
            }
            else
            {
                _atk = false;                                             // 장면 끝: 곧바로 따라가기로 돌아가 영웅 곁으로 달려온다
                _x = _toX - _dirX * RecoilDist; _y = _toY - _dirY * RecoilDist;
                l.X = _x; l.Y = _y; Look = l;
                return;
            }
            _x = x; _y = y; l.X = x; l.Y = y;
            Look = l;
        }

        /// <summary>공격 장면의 전체 길이(ms). 테스트/연출 확인용.</summary>
        public float AttackTotalMs { get { return WindupMs + _rollMs + BumpMs + RecoilMs + DizzyMs; } }
    }
}
