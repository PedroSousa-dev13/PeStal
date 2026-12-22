using SymDsp.StdLib;

namespace SymDsp.Examples
{
    /// <summary>
    /// A feedback delay in the style of tape and bucket-brigade units: every repeat passes through a low cut,
    /// a high cut and gentle saturation, so the echoes get darker, thinner and softer as they fade.
    /// </summary>
    public class AnalogDelay : DspEffect
    {
        private const double MaxDelaySeconds = 2.0;

        public override Signal Build(Signal input)
        {
            var timeMs = Param("timeMS", defaultValue: 350.0, min: 1.0, max: 2000.0);
            var feedback = Param("feedback", defaultValue: 0.45, min: 0.0, max: 0.95);
            var lowCutHz = Param("lowCut", defaultValue: 150.0, min: 20.0, max: 2000.0);
            var highCutHz = Param("highCut", defaultValue: 3500.0, min: 500.0, max: 18000.0);
            var mix = Param("mix", defaultValue: 0.35, min: 0.0, max: 1.0);

            Signal delaySamples = timeMs * 0.001 * SampleRate;
            Signal repeats = 0.0;

            input.DelayFeedback(
                delaySamples,
                (x, delayed) =>
                {
                    repeats = DspMath.Tanh(delayed.ButterworthHP2(lowCutHz).ButterworthLP2(highCutHz));

                    return x + (repeats * feedback);
                },
                MaxDelaySeconds);

            return input.DryWetMix(repeats, mix);
        }
    }
}
