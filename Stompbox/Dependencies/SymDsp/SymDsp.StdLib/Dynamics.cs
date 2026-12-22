namespace SymDsp.StdLib;

public static class Dynamics
{
    /// <summary>
    /// Soft-knee downward gate matching Faust's simple_gate.
    /// </summary>
    public static Signal SimpleGate(
        this Signal input,
        Signal thresholdDb,
        Signal attackSec,
        Signal releaseSec,
        Signal softnessDb,
        Signal strengthDb)
    {
        Signal inDb = input.AmpFollowerAR(attackSec, releaseSec).LinearToDb();
        Signal diff = inDb - thresholdDb;

        // Guard against softnessDb == 0 with a tiny floor (1e-6)
        Signal safeSoft = DspMath.Max(softnessDb, 1e-6);
        Signal clampedRatio = DspMath.Max(DspMath.Min(diff, safeSoft), 0.0) / safeSoft;
        Signal gateGain = ((1.0 - clampedRatio) * -strengthDb).DbToLinear();

        return input * gateGain;
    }

    /// <summary>
    /// A compressor's static curve: how many dB to reduce a level of inputDb by. No reduction below the knee;
    /// above it, the level over the threshold is divided by the ratio; across the knee (kneeDb wide, centered on
    /// the threshold) a quadratic joins the two smoothly. A knee of 0 is a hard knee.
    /// (Giannoulis, Massberg and Reiss, "Digital Dynamic Range Compressor Design", JAES 2012.)
    /// </summary>
    public static Signal CompressorReductionDb(Signal inputDb, Signal thresholdDb, Signal ratio, Signal kneeDb)
    {
        Signal over = inputDb - thresholdDb;
        Signal slope = 1.0 - (1.0 / ratio);

        Signal aboveKnee = slope * over;

        // The quadratic only applies where |2·over| <= knee, so the floor just keeps a 0 knee from dividing by 0.
        Signal intoKnee = over + (kneeDb * 0.5);
        Signal inKnee = slope * intoKnee * intoKnee / (2.0 * DspMath.Max(kneeDb, 1e-6));

        return DspMath.Select(
            (2.0 * over) < -kneeDb,
            0.0,
            DspMath.Select((2.0 * over) > kneeDb, aboveKnee, inKnee));
    }

    /// <summary>
    /// A feed-forward compressor's gain (linear, at most 1) for this input. The reduction is computed from the
    /// instantaneous level in dB, then smoothed: release first (a peak hold that decays), then attack, so the
    /// attack and release times act independently ("smooth decoupled peak detector", Giannoulis et al. 2012).
    /// Time constants are exp(-1/(t·SR)) one-poles.
    /// </summary>
    public static Signal CompressorGain(
        this Signal input,
        Signal thresholdDb,
        Signal ratio,
        Signal kneeDb,
        Signal attackSec,
        Signal releaseSec)
    {
        Signal sampleRate = DspGraph.SampleRate;

        Signal attack = DspMath.Exp(-1.0 / (attackSec * sampleRate));
        Signal release = DspMath.Exp(-1.0 / (releaseSec * sampleRate));

        Signal reduction = CompressorReductionDb(input.LinearToDb(), thresholdDb, ratio, kneeDb);

        Signal held = reduction.Feedback((r, prev) => DspMath.Max(r, (release * prev) + ((1.0 - release) * r)));
        Signal smoothed = held.Feedback((h, prev) => (attack * prev) + ((1.0 - attack) * h));

        return (-smoothed).DbToLinear();
    }

    /// <summary>
    /// Hard-knee gate with hold time matching Faust's gate_mono / gate_gain_mono.
    /// </summary>
    public static Signal GateMono(
        this Signal input,
        Signal thresholdDb,
        Signal attackSec,
        Signal holdSec,
        Signal releaseSec)
    {
        Signal minRate = DspMath.Min(attackSec, releaseSec);
        Signal inLevel = input.AmpFollowerAR(minRate, minRate);
        Signal rawGateSig = inLevel > thresholdDb.DbToLinear();

        // Reset hold counter when raw gate drops from 1.0 to 0.0
        Signal holdReset = rawGateSig < rawGateSig.Prev();
        Signal holdSamples = DspMath.Floor(holdSec * DspGraph.SampleRate);

        Signal holdCounter = holdReset.Feedback((reset, prevCount) =>
            DspMath.Max(reset * holdSamples, prevCount - 1.0));

        Signal holdSig = holdCounter > 0.0;
        Signal extendedGate = DspMath.Max(rawGateSig, holdSig);
        Signal smoothedGain = extendedGate.AmpFollowerAR(attackSec, releaseSec);

        return input * smoothedGain;
    }
}
