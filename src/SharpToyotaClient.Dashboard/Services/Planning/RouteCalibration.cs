namespace SharpToyotaClient.Dashboard.Services.Planning;

/// <summary>Least-squares fit of the physical route model on the stored trips.</summary>
/// <remarks>
/// The model is linear in its four unknowns:
/// <c>E/km = Crr·m·g/3600/η + ½ρ·CdA·v_rel²/3600/η + (P_aux + P_heat·max(0,20−T))/v</c>.
/// A non-negative least-squares solve keeps every coefficient physical, and every fifth trip is held
/// out so the reported error is an honest out-of-sample number.
/// </remarks>
public static class RouteCalibration
{
    /// <summary>Air density at sea level, in kg/m³.</summary>
    public const double AirDensity = 1.225;

    /// <summary>Drivetrain efficiency assumed by the fit and the model.</summary>
    public const double Efficiency = 0.90;

    /// <summary>Trips needed before a fit is attempted.</summary>
    internal const int MinSamples = 25;

    /// <summary>Every n-th sample is kept out of the fit.</summary>
    internal const int HoldoutEvery = 5;

    /// <summary>Fits the coefficients, or returns <see langword="null"/> when there is too little data.</summary>
    /// <param name="samples">Measured trips, any order.</param>
    /// <param name="massKg">Vehicle mass.</param>
    /// <param name="windFactor">Share of the 10 m wind the car sees.</param>
    public static CalibrationFitResult? Fit(
        IReadOnlyList<CalibrationSample> samples,
        double massKg,
        double windFactor)
    {
        ArgumentNullException.ThrowIfNull(samples);

        var usable = samples
            .Where(sample => sample.DistanceKm >= 2 && sample.SpeedKmh >= 15 && sample.EnergyKwh > 0.05)
            .ToList();

        if (usable.Count < MinSamples)
        {
            return null;
        }

        var trainRows = new List<double[]>(usable.Count);
        var trainValues = new List<double>(usable.Count);
        var trainSamples = new List<CalibrationSample>(usable.Count);
        var testSamples = new List<CalibrationSample>(usable.Count);

        for (var index = 0; index < usable.Count; index++)
        {
            var sample = usable[index];
            if (index % HoldoutEvery == 0)
            {
                testSamples.Add(sample);
                continue;
            }

            trainRows.Add(BuildRow(sample, massKg, windFactor));
            trainValues.Add(sample.EnergyKwh / sample.DistanceKm);
            trainSamples.Add(sample);
        }

        if (trainSamples.Count < MinSamples - (MinSamples / HoldoutEvery) || testSamples.Count < 4)
        {
            return null;
        }

        var weights = Solve(trainRows, trainValues);
        if (weights is null)
        {
            return null;
        }

        var model = new RouteCalibrationModel(
            Vin: "fit",
            Crr: weights[0],
            Cda: weights[1],
            AuxKw: weights[2],
            HeatKwPerC: weights[3],
            MassKg: massKg,
            WindFactor: windFactor,
            Samples: trainSamples.Count,
            HoldoutSamples: testSamples.Count,
            RmseKwhPer100Km: 0,
            R2: 0,
            FittedUtc: DateTimeOffset.UtcNow,
            Version: RouteCalibrationModel.CurrentVersion);

        var squaredTestError = testSamples.Sum(sample =>
        {
            var residual = (Predict(model, sample) - (sample.EnergyKwh / sample.DistanceKm)) * 100;
            return residual * residual;
        });

        var rmse = Math.Sqrt(squaredTestError / testSamples.Count);

        var all = trainSamples.Concat(testSamples).ToList();
        var mean = all.Average(sample => sample.EnergyKwh / sample.DistanceKm);
        var total = all.Sum(sample => Math.Pow((sample.EnergyKwh / sample.DistanceKm) - mean, 2));
        var residualSum = all.Sum(sample =>
            Math.Pow((sample.EnergyKwh / sample.DistanceKm) - Predict(model, sample), 2));
        var r2 = total > 0 ? Math.Max(0, 1 - (residualSum / total)) : 0;

        return new CalibrationFitResult(
            Math.Round(weights[0], 5),
            Math.Round(weights[1], 3),
            Math.Round(weights[2], 3),
            Math.Round(weights[3], 4),
            trainSamples.Count,
            testSamples.Count,
            Math.Round(rmse, 2),
            Math.Round(r2, 3),
            model.IsPlausible);
    }

    /// <summary>Model prediction for one sample, in kWh/km.</summary>
    /// <param name="model">Fitted model.</param>
    /// <param name="sample">Measured trip.</param>
    internal static double Predict(RouteCalibrationModel model, CalibrationSample sample) =>
        model.ConsumptionPerKm(sample.SpeedKmh, sample.HeadwindKmh, sample.TemperatureC);

    private static double[] BuildRow(CalibrationSample sample, double massKg, double windFactor)
    {
        var speed = Math.Max(sample.SpeedKmh, 5);
        var velocity = speed / 3.6;
        var relative = Math.Max(velocity + (windFactor * (sample.HeadwindKmh / 3.6)), 0.5);

        return
        [
            massKg * 9.81 / 3600d / Efficiency,
            0.5 * AirDensity * relative * relative / 3600d / Efficiency,
            1 / speed,
            Math.Max(0, 20 - sample.TemperatureC) / speed,
        ];
    }

    /// <summary>
    /// Solves a non-negative least-squares problem by an active-set method: solve the scaled normal
    /// equations with Cholesky, drop the most negative coefficient and repeat. Deterministic and exact
    /// for the four-parameter model, unlike an iterative sweep on a badly scaled system.
    /// </summary>
    private static double[]? Solve(IReadOnlyList<double[]> rows, IReadOnlyList<double> values)
    {
        const int n = 4;
        var matrix = new double[n, n];
        var vector = new double[n];

        for (var row = 0; row < rows.Count; row++)
        {
            var x = rows[row];
            var y = values[row];
            for (var i = 0; i < n; i++)
            {
                vector[i] += x[i] * y;
                for (var j = 0; j < n; j++)
                {
                    matrix[i, j] += x[i] * x[j];
                }
            }
        }

        var active = new List<int> { 0, 1, 2, 3 };
        while (active.Count > 0)
        {
            var weights = SolveSubset(matrix, vector, active);
            if (weights is null)
            {
                return null;
            }

            var worst = -1;
            var worstValue = 0d;
            for (var index = 0; index < active.Count; index++)
            {
                if (weights[index] < worstValue)
                {
                    worstValue = weights[index];
                    worst = index;
                }
            }

            if (worst < 0)
            {
                var full = new double[n];
                for (var index = 0; index < active.Count; index++)
                {
                    full[active[index]] = weights[index];
                }

                return full;
            }

            active.RemoveAt(worst);
        }

        return null;
    }

    private static double[]? SolveSubset(double[,] matrix, double[] vector, List<int> active)
    {
        var size = active.Count;
        var scaled = new double[size, size];
        var target = new double[size];
        var scale = new double[size];

        for (var i = 0; i < size; i++)
        {
            scale[i] = Math.Sqrt(Math.Max(matrix[active[i], active[i]], 0));
            if (scale[i] <= 1e-15)
            {
                return null;
            }

            target[i] = vector[active[i]] / scale[i];
            for (var j = 0; j < size; j++)
            {
                scaled[i, j] = matrix[active[i], active[j]] / (scale[i] * scale[j]);
            }
        }

        var lower = new double[size, size];
        for (var i = 0; i < size; i++)
        {
            for (var j = 0; j <= i; j++)
            {
                var sum = scaled[i, j];
                for (var k = 0; k < j; k++)
                {
                    sum -= lower[i, k] * lower[j, k];
                }

                if (i == j)
                {
                    if (sum <= 1e-12)
                    {
                        return null;
                    }

                    lower[i, i] = Math.Sqrt(sum);
                }
                else
                {
                    lower[i, j] = sum / lower[j, j];
                }
            }
        }

        var intermediate = new double[size];
        for (var i = 0; i < size; i++)
        {
            var sum = target[i];
            for (var k = 0; k < i; k++)
            {
                sum -= lower[i, k] * intermediate[k];
            }

            intermediate[i] = sum / lower[i, i];
        }

        var weights = new double[size];
        for (var i = size - 1; i >= 0; i--)
        {
            var sum = intermediate[i];
            for (var k = i + 1; k < size; k++)
            {
                sum -= lower[k, i] * weights[k];
            }

            weights[i] = sum / lower[i, i];
        }

        for (var i = 0; i < size; i++)
        {
            weights[i] /= scale[i];
        }

        return weights;
    }
}

