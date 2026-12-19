# ADR 0001 — .NET 10 and headless validation

Status: Accepted for N0.

Use C# on `net10.0` because the desktop engine needs a managed runtime and
.NET 10 is an LTS release. Use an SDK in the .NET 10 family with `global.json`
and check in NuGet lock files. The solution uses the SDK-native `.slnx` format.
CI uses Windows and Linux to build the solution and run xUnit headlessly.

The issue requires deterministic behavior, which the runtime version alone
cannot guarantee. Use explicit integer RNG and ID algorithms, fixed tick indices
and golden vectors. Use explicit tolerances for floating-point frame operations
involving trig. Test native surface and GPU behavior separately in the desktop
smoke. See the [official .NET support lifecycle](https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core).
