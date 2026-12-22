using SymDsp.StdLib;

namespace SymDsp.Examples
{
    public class MultibandNoiseGate : DspEffect
    {
        public override Signal Build(Signal input)
        {
            var threshold = Param("threshold", defaultValue: -40.0, min: -90.0, max: 0.0);
            var attackMs = Param("attackMS", defaultValue: 5.0, min: 0.1, max: 200.0);
            var releaseMs = Param("releaseMS", defaultValue: 80.0, min: 5.0, max: 1000.0);
            var softness = Param("softness", defaultValue: 6.0, min: 0.1, max: 24.0);
            var strength = Param("strength", defaultValue: 24.0, min: 0.0, max: 60.0);

            Signal attSec = attackMs * 0.001;
            Signal relSec = releaseMs * 0.001;

            // Equivalent to Faust: fi.crossover4LR4(128, 1200, 8000) : (gate, gate, gate, gate) :> _
            return input
                .Crossover4LR4(128.0, 1200.0, 8000.0)
                .Select(band => band.SimpleGate(threshold, attSec, relSec, softness, strength))
                .Aggregate((a, b) => a + b);
        }
    }
}
