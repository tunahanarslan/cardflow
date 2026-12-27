# Runs a dotnet command inside the official .NET 10 SDK image, for computers without that SDK.
#
#   .\scripts\dotnet.ps1 build Cardflow.slnx
#   .\scripts\dotnet.ps1 test --project tests/Cardflow.UnitTests/Cardflow.UnitTests.csproj
#   .\scripts\dotnet.ps1 test --project tests/Cardflow.IntegrationTests/Cardflow.IntegrationTests.csproj
#
# The Docker socket is shared because the integration tests start their own Kafka and PostgreSQL containers.
$repo = Split-Path $PSScriptRoot
docker run --rm --memory 3g `
  -v "${repo}:/work" -w /work `
  -v cardflow-nuget:/root/.nuget/packages `
  -v cardflow-artifacts:/artifacts -e ArtifactsPath=/artifacts `
  -v /var/run/docker.sock:/var/run/docker.sock `
  --add-host host.docker.internal:host-gateway -e TESTCONTAINERS_HOST_OVERRIDE=host.docker.internal `
  -e DOTNET_NOLOGO=1 -e DOTNET_CLI_TELEMETRY_OPTOUT=1 `
  mcr.microsoft.com/dotnet/sdk:10.0 dotnet @args
exit $LASTEXITCODE
