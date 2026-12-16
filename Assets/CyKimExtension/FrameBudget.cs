using System.Threading;
using Cysharp.Threading.Tasks;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace Util
{
    /// <summary>
    /// 한 프레임에 쓴 처리 시간을 스톱워치로 잰다. 임계값(초)을 넘으면 한 프레임 쉬고 남은 일을 이어 간다.
    /// </summary>
    /// <remarks>
    /// 반복 처리에서 한 단위가 끝날 때마다 <see cref="WaitIfOver"/>를 await한다. 임계값 안이면 바로 돌아오고,
    /// 넘었으면 다음 프레임까지 기다린 뒤 스톱워치를 다시 잰다.
    /// <code>
    /// var budget = new FrameBudget();
    /// foreach (var item in items)
    /// {
    ///     Process(item);
    ///     await budget.WaitIfOver(token);
    /// }
    /// </code>
    /// </remarks>
    public sealed class FrameBudget
    {
        public const float DEFAULT_THRESHOLD_SECONDS = 0.03f;

        private readonly Stopwatch _stopwatch = Stopwatch.StartNew();
        private readonly float _thresholdSeconds;

        public FrameBudget(float thresholdSeconds = DEFAULT_THRESHOLD_SECONDS)
        {
            _thresholdSeconds = thresholdSeconds;
        }

        /// <summary>임계값을 넘겨 한 프레임 쉰 횟수.</summary>
        public int YieldCount { get; private set; }

        /// <summary>이번 프레임에 쓴 시간이 임계값을 넘었는지.</summary>
        public bool IsOver => _stopwatch.Elapsed.TotalSeconds > _thresholdSeconds;

        public UniTask WaitIfOver(CancellationToken token)
        {
            return IsOver ? WaitNextFrame(token) : UniTask.CompletedTask;
        }

        private async UniTask WaitNextFrame(CancellationToken token)
        {
            await UniTask.NextFrame(token);
            YieldCount++;
            _stopwatch.Restart();
        }
    }
}
