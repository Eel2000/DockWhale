using System.Runtime.Versioning;

// The code under test is Windows-only (services, registry, UAC, batch-script fakes).
[assembly: SupportedOSPlatform("windows")]
