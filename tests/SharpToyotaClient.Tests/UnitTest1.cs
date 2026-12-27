using SharpToyotaClient.Const;
using SharpToyotaClient.Interfaces;
using SharpToyotaClient.Models;
using SharpToyotaClient.Services;
using Xunit;

namespace SharpToyotaClient.Tests
{
    public class UnitTest1
    {
        // To run these tests, you need to set the environment variables TOYOTA_USERNAME and TOYOTA_PASSWORD
        // with your Toyota Connected Services credentials.
        // In PowerShell, run:
        // $env:TOYOTA_USERNAME = "your_username_here"
        // $env:TOYOTA_PASSWORD = "your_password_here"
        // Then execute: dotnet test
        // Note: These variables are not persisted; set them in each session or use a script.

        private const string UsernameEnv = "TOYOTA_USERNAME";
        private const string PasswordEnv = "TOYOTA_PASSWORD";

        private static IMyToyotaClient CreateClient()
        {
            var username = Environment.GetEnvironmentVariable(UsernameEnv);
            var password = Environment.GetEnvironmentVariable(PasswordEnv);

            if (string.IsNullOrEmpty(username) || string.IsNullOrEmpty(password))
            {
                // Live integration tests: skip (green) when no credentials are present so the
                // offline unit suite can run in CI and containers.
                Assert.Skip("Set TOYOTA_USERNAME and TOYOTA_PASSWORD to run the live integration tests.");
            }

            return new MyToyotaClient()
                .UseCredentials(username!, password!)
                .UseTimeout(30);
        }

        [Fact]
        public void ClientVersion_IsAcceptedByTheGateway()
        {
            // Toyota's gateway rejects retired app versions ("2.14.0 is not allowed"), so the constant
            // must stay at or above the version the reference implementation announces, and the options
            // default must follow it (the value is also the x-client-ref HMAC key).
            Assert.Equal(Constants.CLIENT_VERSION, new ToyotaApiSettings().ClientVersion);
            Assert.True(
                Version.TryParse(Constants.CLIENT_VERSION, out var version) && version >= new Version(2, 26),
                $"Toyota rejects app versions older than 2.26; CLIENT_VERSION is {Constants.CLIENT_VERSION}.");
        }

        [Fact]
        public void ClientOsName_IsSetForTheGatewayHeader()
        {
            // Since 2026-12-16 the gateway answers 403 {"detailedDescription":"Missing required field: x-osname"}.
            Assert.False(string.IsNullOrWhiteSpace(Constants.CLIENT_OS_NAME));
            Assert.Equal(Constants.CLIENT_OS_NAME, new ToyotaApiSettings().OsName);
        }

        [Fact]
        public void KilometersUnit_IsCorrect()
        {
            Assert.Equal("km", Constants.KILOMETERS_UNIT);
        }

        [Fact]
        public void MilesUnit_IsCorrect()
        {
            Assert.Equal("mi", Constants.MILES_UNIT);
        }

        [Fact]
        public void LToMpgFactor_IsCorrect()
        {
            Assert.Equal(235.215, Constants.L_TO_MPG_FACTOR);
        }

        [Fact]
        public void MlToLFactor_IsCorrect()
        {
            Assert.Equal(1000.0, Constants.ML_TO_L_FACTOR);
        }

        [Fact]
        public void MlToGalFactor_IsCorrect()
        {
            Assert.Equal(3785.0, Constants.ML_TO_GAL_FACTOR);
        }

        [Fact]
        public void KmToMilesFactor_IsCorrect()
        {
            Assert.Equal(0.621371192, Constants.KM_TO_MILES_FACTOR);
        }

        [Fact]
        public void MilesToKmFactor_IsCorrect()
        {
            Assert.Equal(1.60934, Constants.MILES_TO_KM_FACTOR);
        }

        [Fact]
        public async Task LoginAsync_ShouldSucceed()
        {
            var client = CreateClient();
            var result = await client.LoginAsync(TestContext.Current.CancellationToken);
            Assert.True(result);
        }

        [Fact]
        public async Task GetVehiclesAsync_ShouldReturnVehicles()
        {
            var client = CreateClient();
            await client.LoginAsync(TestContext.Current.CancellationToken);
            var vehicles = await client.GetVehiclesAsync(TestContext.Current.CancellationToken);
            Assert.NotNull(vehicles);
            Assert.NotNull(vehicles.Payload);
            Assert.True(vehicles.Payload.Any());
        }

        [Fact]
        public async Task GetElectricAsync_ShouldReturnData()
        {
            var client = CreateClient();
            await client.LoginAsync(TestContext.Current.CancellationToken);
            var vehicles = await client.GetVehiclesAsync(TestContext.Current.CancellationToken);
            Assert.NotNull(vehicles);
            Assert.NotNull(vehicles.Payload);
            Assert.True(vehicles.Payload.Any());
            var vehicle = vehicles.Payload[0];
            Assert.NotNull(vehicle);
            var vin = vehicle.Vin;
            Assert.NotNull(vin);
            var result = await client.GetElectricAsync(vin, TestContext.Current.CancellationToken);
            Assert.NotNull(result);
            // Add more assertions based on expected data
        }

        [Fact]
        public async Task GetElectricRealtimeStatusAsync_ShouldReturnData()
        {
            var client = CreateClient();
            await client.LoginAsync(TestContext.Current.CancellationToken);
            var vehicles = await client.GetVehiclesAsync(TestContext.Current.CancellationToken);
            Assert.NotNull(vehicles);
            Assert.NotNull(vehicles.Payload);
            Assert.True(vehicles.Payload.Any());
            var vehicle = vehicles.Payload[0];
            Assert.NotNull(vehicle);
            var vin = vehicle.Vin;
            Assert.NotNull(vin);
            var result = await client.GetElectricRealtimeStatusAsync(vin, TestContext.Current.CancellationToken);
            Assert.NotNull(result);
            // Wait for the car to be contacted, as in the console app
            await Task.Delay(2 * 60 * 1000, TestContext.Current.CancellationToken); // Wait 2 minutes
        }

        [Fact]
        public async Task GetLocationAsync_ShouldReturnData()
        {
            var client = CreateClient();
            await client.LoginAsync(TestContext.Current.CancellationToken);
            var vehicles = await client.GetVehiclesAsync(TestContext.Current.CancellationToken);
            Assert.NotNull(vehicles);
            Assert.NotNull(vehicles.Payload);
            Assert.True(vehicles.Payload.Any());
            var vehicle = vehicles.Payload[0];
            Assert.NotNull(vehicle);
            var vin = vehicle.Vin;
            Assert.NotNull(vin);
            var result = await client.GetLocationAsync(vin, TestContext.Current.CancellationToken);
            Assert.NotNull(result);
        }

        [Fact]
        public async Task GetHealthStatusAsync_ShouldReturnData()
        {
            var client = CreateClient();
            await client.LoginAsync(TestContext.Current.CancellationToken);
            var vehicles = await client.GetVehiclesAsync(TestContext.Current.CancellationToken);
            Assert.NotNull(vehicles);
            Assert.NotNull(vehicles.Payload);
            Assert.True(vehicles.Payload.Any());
            var vehicle = vehicles.Payload[0];
            Assert.NotNull(vehicle);
            var vin = vehicle.Vin;
            Assert.NotNull(vin);
            var result = await client.GetHealthStatusAsync(vin, TestContext.Current.CancellationToken);
            Assert.NotNull(result);
        }

        [Fact]
        public async Task GetTelemetryStatusAsync_ShouldReturnData()
        {
            var client = CreateClient();
            await client.LoginAsync(TestContext.Current.CancellationToken);
            var vehicles = await client.GetVehiclesAsync(TestContext.Current.CancellationToken);
            Assert.NotNull(vehicles);
            Assert.NotNull(vehicles.Payload);
            Assert.True(vehicles.Payload.Any());
            var vehicle = vehicles.Payload[0];
            Assert.NotNull(vehicle);
            var vin = vehicle.Vin;
            Assert.NotNull(vin);
            var result = await client.GetTelemetryStatusAsync(vin, TestContext.Current.CancellationToken);
            Assert.NotNull(result);
        }

        [Fact]
        public async Task GetNotificationsAsync_ShouldReturnData()
        {
            var client = CreateClient();
            await client.LoginAsync(TestContext.Current.CancellationToken);
            var vehicles = await client.GetVehiclesAsync(TestContext.Current.CancellationToken);
            Assert.NotNull(vehicles);
            Assert.NotNull(vehicles.Payload);
            Assert.True(vehicles.Payload.Any());
            var vehicle = vehicles.Payload[0];
            Assert.NotNull(vehicle);
            var vin = vehicle.Vin;
            Assert.NotNull(vin);
            var result = await client.GetNotificationsAsync(vin, TestContext.Current.CancellationToken);
            Assert.NotNull(result);
        }

        [Fact]
        public async Task GetRemoteStatusAsync_ShouldReturnData()
        {
            var client = CreateClient();
            await client.LoginAsync(TestContext.Current.CancellationToken);
            var vehicles = await client.GetVehiclesAsync(TestContext.Current.CancellationToken);
            Assert.NotNull(vehicles);
            Assert.NotNull(vehicles.Payload);
            Assert.True(vehicles.Payload.Any());
            var vehicle = vehicles.Payload[0];
            Assert.NotNull(vehicle);
            var vin = vehicle.Vin;
            Assert.NotNull(vin);
            var result = await client.GetRemoteStatusAsync(vin, TestContext.Current.CancellationToken);
            Assert.NotNull(result);
        }

        [Fact]
        public async Task RefreshRemoteStatusAsync_ShouldReturnData()
        {
            var client = CreateClient();
            await client.LoginAsync(TestContext.Current.CancellationToken);
            var vehicles = await client.GetVehiclesAsync(TestContext.Current.CancellationToken);
            Assert.NotNull(vehicles);
            Assert.NotNull(vehicles.Payload);
            Assert.True(vehicles.Payload.Any());
            var vehicle = vehicles.Payload[0];
            Assert.NotNull(vehicle);
            var vin = vehicle.Vin;
            Assert.NotNull(vin);
            var result = await client.RefreshRemoteStatusAsync(vin, TestContext.Current.CancellationToken);
            Assert.NotNull(result);
        }

        [Fact]
        public async Task GetServiceHistoryAsync_ShouldReturnData()
        {
            var client = CreateClient();
            await client.LoginAsync(TestContext.Current.CancellationToken);
            var vehicles = await client.GetVehiclesAsync(TestContext.Current.CancellationToken);
            Assert.NotNull(vehicles);
            Assert.NotNull(vehicles.Payload);
            Assert.True(vehicles.Payload.Any());
            var vehicle = vehicles.Payload[0];
            Assert.NotNull(vehicle);
            var vin = vehicle.Vin;
            Assert.NotNull(vin);
            var result = await client.GetServiceHistoryAsync(vin, TestContext.Current.CancellationToken);
            Assert.NotNull(result);
        }

        [Fact]
        public async Task GetTripsAsync_ShouldReturnData()
        {
            var client = CreateClient();
            await client.LoginAsync(TestContext.Current.CancellationToken);
            var vehicles = await client.GetVehiclesAsync(TestContext.Current.CancellationToken);
            Assert.NotNull(vehicles);
            Assert.NotNull(vehicles.Payload);
            Assert.True(vehicles.Payload.Any());
            var vehicle = vehicles.Payload[0];
            Assert.NotNull(vehicle);
            var vin = vehicle.Vin;
            Assert.NotNull(vin);
            var to = DateOnly.FromDateTime(DateTime.Today);
            var from = to.AddDays(-30);
            var result = await client.GetTripsAsync(vin, from, to, cancellationToken: TestContext.Current.CancellationToken);
            Assert.NotNull(result);
        }

        [Fact]
        public async Task GetClimateSettingsAsync_ShouldReturnData()
        {
            var client = CreateClient();
            await client.LoginAsync(TestContext.Current.CancellationToken);
            var vehicles = await client.GetVehiclesAsync(TestContext.Current.CancellationToken);
            Assert.NotNull(vehicles);
            Assert.NotNull(vehicles.Payload);
            Assert.True(vehicles.Payload.Any());
            var vehicle = vehicles.Payload[0];
            Assert.NotNull(vehicle);
            var vin = vehicle.Vin;
            Assert.NotNull(vin);
            var result = await client.GetClimateSettingsAsync(vin, TestContext.Current.CancellationToken);
            Assert.NotNull(result);
        }

        [Fact]
        public async Task GetClimateStatusAsync_ShouldReturnData()
        {
            var client = CreateClient();
            await client.LoginAsync(TestContext.Current.CancellationToken);
            var vehicles = await client.GetVehiclesAsync(TestContext.Current.CancellationToken);
            Assert.NotNull(vehicles);
            Assert.NotNull(vehicles.Payload);
            Assert.True(vehicles.Payload.Any());
            var vehicle = vehicles.Payload[0];
            Assert.NotNull(vehicle);
            var vin = vehicle.Vin;
            Assert.NotNull(vin);
            var result = await client.GetClimateStatusAsync(vin, TestContext.Current.CancellationToken);
            Assert.NotNull(result);
        }

        [Fact]
        public async Task GetLockStatusAsync_ShouldReturnData()
        {
            var client = CreateClient();
            await client.LoginAsync(TestContext.Current.CancellationToken);
            var vehicles = await client.GetVehiclesAsync(TestContext.Current.CancellationToken);
            Assert.NotNull(vehicles);
            Assert.NotNull(vehicles.Payload);
            Assert.True(vehicles.Payload.Any());
            var vehicle = vehicles.Payload[0];
            Assert.NotNull(vehicle);
            var vin = vehicle.Vin;
            Assert.NotNull(vin);
            var result = await client.GetLockStatusAsync(vin, TestContext.Current.CancellationToken);
            Assert.NotNull(result);
        }

        [Fact]
        public async Task MonitorDrivingTelemetryAsync_EmitsReports_UntilCancelled()
        {
            var client = CreateClient();
            await client.LoginAsync(TestContext.Current.CancellationToken);
            var vehicles = await client.GetVehiclesAsync(TestContext.Current.CancellationToken);
            Assert.NotNull(vehicles);
            Assert.NotNull(vehicles.Payload);
            Assert.True(vehicles.Payload.Any());
            var vehicle = vehicles.Payload[0];
            Assert.NotNull(vehicle);
            var vin = vehicle.Vin;
            Assert.NotNull(vin);

            var reports = new System.Collections.Concurrent.ConcurrentBag<DrivingTelemetrySnapshot>();
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));

            try
            {
                await client.MonitorDrivingTelemetryAsync(
                    vin,
                    report => { reports.Add(report); return Task.CompletedTask; },
                    new DrivingTelemetryOptions
                    {
                        PollingIntervalWhileDriving = TimeSpan.FromSeconds(2),
                        PollingIntervalWhileCharging = TimeSpan.FromSeconds(2),
                        PollingIntervalWhileParked = TimeSpan.FromSeconds(2)
                    },
                    cts.Token);
            }
            catch (OperationCanceledException)
            {
                // Expected: the monitor runs until the token is cancelled.
            }

            Assert.NotEmpty(reports);
        }

        [Fact]
        public void RemoteCommandType_HasExpectedValues()
        {
            var values = Enum.GetValues<RemoteCommandType>();
            Assert.Contains(RemoteCommandType.DoorLock, values);
            Assert.Contains(RemoteCommandType.DoorUnlock, values);
            Assert.Contains(RemoteCommandType.EngineStart, values);
            Assert.Contains(RemoteCommandType.EngineStop, values);
            Assert.Contains(RemoteCommandType.HazardOn, values);
            Assert.Contains(RemoteCommandType.HazardOff, values);
            Assert.Contains(RemoteCommandType.HeadLightOn, values);
            Assert.Contains(RemoteCommandType.HeadLightOff, values);
            Assert.Contains(RemoteCommandType.TrunkOpen, values);
        }
    }
}

