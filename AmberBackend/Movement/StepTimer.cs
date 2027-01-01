using System;
using System.Diagnostics;

namespace AmberBackend.Movement
{
    /// <summary>
    /// Decides when an entity may send its next step, so that steps go out as often as
    /// clients finish playing them. Uses real time, because server ticks run a little
    /// slower than their nominal 100 ms.
    /// </summary>
    public class StepTimer
    {
        // A step may go out up to one tick before the previous one ends. Waiting for the
        // first tick after it ends would leave clients standing still until the step arrives.
        private const double LeadSeconds = 0.1;

        private readonly Func<double> _clock;
        private double _stepEnd = double.NegativeInfinity;

        public StepTimer() : this(() => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency) { }

        /// <param name="clock">Returns the current time in seconds.</param>
        public StepTimer(Func<double> clock)
        {
            _clock = clock;
        }

        public bool IsReady => _clock() >= _stepEnd - LeadSeconds;

        /// <summary>
        /// Call when a step is sent. Steps sent early are added to the end of the previous
        /// one, so the lead never builds up and the average rate matches the durations.
        /// </summary>
        public void Start(float duration)
        {
            _stepEnd = Math.Max(_stepEnd, _clock()) + duration;
        }
    }
}
