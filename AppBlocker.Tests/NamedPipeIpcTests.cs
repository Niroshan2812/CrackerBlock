using System;
using System.Threading.Tasks;
using AppBlocker.Core.IPC;
using Xunit;

namespace AppBlocker.Tests
{
    public class NamedPipeIpcTests
    {
        [Fact]
        public async Task NamedPipe_ServerAndClient_ExchangeMessagesSuccessfully()
        {
            var testPipeName = $"Test_Pipe_{Guid.NewGuid():N}";
            bool pingReceived = false;

            // Setup Server
            await using var server = new NamedPipeIpcServer(testPipeName, async (request) =>
            {
                await Task.Yield();
                if (request.Command == IpcConstants.Commands.Ping)
                {
                    pingReceived = true;
                    return IpcResponse.Ok(request.Id, "Pong");
                }

                if (request.Command == "Echo")
                {
                    return IpcResponse.Ok(request.Id, request.Payload);
                }

                return IpcResponse.Error(request.Id, "Unknown command");
            });

            server.Start();
            await Task.Delay(100);

            // Setup Client
            var client = new NamedPipeIpcClient(testPipeName);

            // Test Ping
            var pingResponse = await client.SendCommandAsync(IpcConstants.Commands.Ping, timeoutMs: 3000);
            Assert.True(pingResponse.Success);
            Assert.Equal("Pong", pingResponse.Message);
            Assert.True(pingReceived);

            // Test Echo command
            var echoResponse = await client.SendCommandAsync("Echo", new { Test = "Hello IPC" }, timeoutMs: 3000);
            Assert.True(echoResponse.Success);
            Assert.Contains("Hello IPC", echoResponse.Message ?? "");

            // Stop server
            await server.StopAsync();

            // Client should fail gracefully when server is stopped
            var failResponse = await client.SendCommandAsync(IpcConstants.Commands.Ping, timeoutMs: 1000);
            Assert.False(failResponse.Success);
        }

        [Fact]
        public async Task NamedPipe_ClientAndServer_EnforceAuthenticatedSessionToken()
        {
            var testPipeName = $"Test_AuthPipe_{Guid.NewGuid():N}";
            string? activeToken = null;

            await using var server = new NamedPipeIpcServer(testPipeName, async (request) =>
            {
                await Task.Yield();
                if (request.Command == IpcConstants.Commands.AuthenticateSession)
                {
                    var dto = request.GetPayload<AuthenticateSessionDto>();
                    if (dto?.Pin == "4321")
                    {
                        activeToken = "TEST_SESSION_TOKEN_256BIT";
                        return IpcResponse.Ok(request.Id, "Authenticated", new AuthSessionResponseDto
                        {
                            SessionToken = activeToken,
                            ExpiresAtUtc = DateTime.UtcNow.AddHours(1)
                        });
                    }
                    return IpcResponse.Error(request.Id, "Invalid PIN");
                }

                if (request.Command == IpcConstants.Commands.PauseBlocking)
                {
                    if (request.SessionToken != activeToken || string.IsNullOrEmpty(activeToken))
                    {
                        return IpcResponse.Error(request.Id, "Unauthorized");
                    }
                    return IpcResponse.Ok(request.Id, "Paused");
                }

                return IpcResponse.Ok(request.Id, "ReadOnlyOk");
            });

            server.Start();
            await Task.Delay(100);

            var client = new NamedPipeIpcClient(testPipeName);

            // Unauthenticated mutating command must be rejected
            var unauthResp = await client.SendCommandAsync(IpcConstants.Commands.PauseBlocking, new PauseBlockingDto { DurationMinutes = 5 });
            Assert.False(unauthResp.Success);

            // Authenticate with wrong PIN fails
            Assert.False(await client.AuthenticateSessionAsync("0000"));

            // Authenticate with valid PIN succeeds and stores token
            Assert.True(await client.AuthenticateSessionAsync("4321"));
            Assert.Equal("TEST_SESSION_TOKEN_256BIT", client.SessionToken);

            // Authenticated mutating command succeeds
            var authResp = await client.SendCommandAsync(IpcConstants.Commands.PauseBlocking, new PauseBlockingDto { DurationMinutes = 5 });
            Assert.True(authResp.Success);

            // Revoking session clears token
            await client.RevokeSessionAsync();
            Assert.Null(client.SessionToken);

            await server.StopAsync();
        }
    }
}
