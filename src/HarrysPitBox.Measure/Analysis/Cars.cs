// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0. If a copy of the MPL was
// not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

namespace SetupCoach.Core.Analysis;

/// <summary>
/// Per-car facts the telemetry doesn't carry. Wheelbases are the real series' rule-book values (iRacing
/// models the real cars); precision barely matters, since it only scales the neutral steering angle.
/// </summary>
public static class Cars
{

    static readonly Dictionary<string, double> Wheelbases = new(StringComparer.Ordinal)
    {
        // ARCA Menards: 110 in (values in metres, as the Python prototype has them)
        ["stockcars2 arcachevy25"] = 2.794, ["stockcars2 arcaford25"] = 2.794, ["stockcars2 arcatoyota25"] = 2.794,
        // Xfinity: 110 in
        ["stockcars2 camaro2019"] = 2.794, ["stockcars2 mustang2019"] = 2.794, ["stockcars2 supra2019"] = 2.794,
        ["stockcars2 camry2015"] = 2.794, ["stockcars2 nwcamaro2014"] = 2.794, ["stockcars2 nwford2013"] = 2.794,
        // Cup, every generation iRacing has (Next Gen included): 110 in
        ["stockcars chevymontecarlo87"] = 2.794, ["stockcars chevymontecarlo03"] = 2.794, ["stockcars buicklesabre87"] = 2.794,
        ["stockcars fordthunderbird87"] = 2.794, ["stockcars pontiacgrandprix87"] = 2.794, ["stockcars fordtaurus03"] = 2.794,
        ["stockcars impala"] = 2.794, ["stockcars chevyss"] = 2.794, ["stockcars fordfusion"] = 2.794, ["stockcars toyotacamry"] = 2.794,
        ["stockcars camarozl12018"] = 2.794, ["stockcars fordmustang2019"] = 2.794,
        ["stockcars chevycamarozl12022"] = 2.794, ["stockcars fordmustang2022"] = 2.794, ["stockcars toyotacamry2022"] = 2.794,
        ["stockcars2 chevy"] = 2.794,
        // Short-track asphalt: Super Late Model 104 in; SK Modified 104 in; Street Stock ~108 in (stock-frame sedans)
        ["superlatemodel"] = 2.642, ["skmodified tour"] = 2.642, ["streetstock streetstock2"] = 2.743, ["streetstock streetstock3"] = 2.743,
        ["streetstock"] = 2.743,
        // NASCAR trucks: 112 in
        ["trucks silverado"] = 2.845, ["trucks silverado2019"] = 2.845, ["trucks silverado2015"] = 2.845,
        ["trucks fordf150"] = 2.845, ["trucks toyotatundra2022"] = 2.845, ["trucks ram2026"] = 2.845,
        ["trucks tundra2015"] = 2.845,
        // Road cars, only where a source is solid (2026-10-25); everything else uses TypicalWheelbase, flagged.
        // BMW M4 GT3 2,917 mm (TopSpeed); Porsche 911 Cup 992 2,456 mm (iRacing's car page); MX-5 ND 2,310 mm and
        // GR86 2,575 mm (the road cars' published figures, which the spec race cars keep).
        ["bmwm4gt3"] = 2.917, ["porsche992cup"] = 2.456, ["porsche9922cup"] = 2.456,
        ["mx5 mx52016"] = 2.310, ["mx5 cup"] = 2.310, ["toyotagr86"] = 2.575,
        // Late Model Stock: 105 in (rule-book figure from memory, not checked; it only scales the neutral angle)
        ["latemodel2023"] = 2.667,
        // Legends: 73 in (its setup has no steering ratio)
        ["legends ford34c"] = 1.854,
    };

    public static double? Wheelbase(string carPath) => Wheelbases.TryGetValue(carPath, out var w) ? w : null;

    /// <summary>Steering ratios for cars whose garage has no SteeringRatio line. Legends: 12:1 is a
    /// guess (it only scales the balance numbers, which are compared run to run in the same car).</summary>
    static readonly Dictionary<string, double> SteeringRatios = new(StringComparer.Ordinal)
    {
        ["legends ford34c"] = 12,
    };

    public static double? SteeringRatio(string carPath) => SteeringRatios.TryGetValue(carPath, out var r) ? r : null;

    /// <summary>For a car Harry doesn't know yet: typical values, so its runs still open. Balance numbers are compared
    /// run to run in the same car, so a guess only shifts the absolute angle; slides, coaching and the replay don't use
    /// them. The guess is flagged (RunAnalysis.*Guessed, and in Harry's working) so real values get added.</summary>
    public const double TypicalWheelbase = 2.7, TypicalSteeringRatio = 13;
}
