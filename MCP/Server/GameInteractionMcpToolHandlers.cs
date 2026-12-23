using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using DTXManiaCX.MCP.Server.Services;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace DTXManiaCX.MCP.Server.Tools;

/// <summary>
/// Model Context Protocol tool handlers that map MCP calls to the existing game interaction service.
/// </summary>
[McpServerToolType]
public class GameInteractionMcpToolHandlers
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly GameInteractionService _interactionService;

    public GameInteractionMcpToolHandlers(GameInteractionService interactionService)
    {
        _interactionService = interactionService;
    }

    [McpServerTool(Name = "game_click", Title = "Click in Game Window")]
    [Description("Click at a specific position on the 1280x720 game screen (the same coordinates as game_screenshot). The game accepts the left button only.")]
    public async Task<CallToolResult> ClickAsync(
        [Description("Game client identifier")]
        string client_id,
        [Description("X coordinate on the 1280x720 game screen (the same coordinates as game_screenshot)")]
        int x,
        [Description("Y coordinate on the 1280x720 game screen (the same coordinates as game_screenshot)")]
        int y,
        [Description("Mouse button to click; the game accepts the left button only")]
        string button = "left",
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (string.IsNullOrWhiteSpace(client_id))
        {
            return BuildResult(false, "client_id cannot be null, empty, or whitespace.", new { action = "click" });
        }

        var normalizedButton = button?.Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(normalizedButton) ||
            (normalizedButton != "left" && normalizedButton != "right" && normalizedButton != "middle"))
        {
            return BuildResult(false, "button must be one of: left, right, middle.", new { action = "click", client_id, button });
        }

        var (success, message) = await _interactionService.ClickAsync(client_id, x, y, normalizedButton, cancellationToken);

        var payload = new
        {
            action = "click",
            client_id,
            coordinates = new { x, y },
            button = normalizedButton
        };

        return BuildResult(success, message, payload);
    }

    [McpServerTool(Name = "game_drag", Title = "Drag in Game Window")]
    public async Task<CallToolResult> DragAsync(
        string client_id,
        int start_x,
        int start_y,
        int end_x,
        int end_y,
        int duration_ms = 500,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (string.IsNullOrWhiteSpace(client_id))
        {
            return BuildResult(false, "client_id is required", null);
        }

        if (duration_ms <= 0)
        {
            return BuildResult(false, "duration_ms must be a positive value", new { action = "drag", client_id, duration_ms });
        }

        var (success, message) = await _interactionService.DragAsync(client_id, start_x, start_y, end_x, end_y, duration_ms, cancellationToken);

        var payload = new
        {
            action = "drag",
            client_id,
            start_coordinates = new { x = start_x, y = start_y },
            end_coordinates = new { x = end_x, y = end_y },
            duration_ms
        };

        return BuildResult(success, message, payload);
    }

    [McpServerTool(Name = "game_get_state", Title = "Get Game State", ReadOnly = true, Idempotent = true)]
    public async Task<CallToolResult> GetStateAsync(
        string client_id,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (string.IsNullOrWhiteSpace(client_id))
        {
            return BuildResult(false, "client_id is required", null);
        }

        var (success, message, state) = await _interactionService.GetGameStateAsync(client_id, cancellationToken);

        var payload = new
        {
            client_id,
            game_state = state
        };

        return BuildResult(success, message, payload);
    }

    [McpServerTool(Name = "game_get_window_info", Title = "Get Game Window", ReadOnly = true, Idempotent = true)]
    public async Task<CallToolResult> GetWindowInfoAsync(
        string client_id,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (string.IsNullOrWhiteSpace(client_id))
        {
            return BuildResult(false, "client_id is required", null);
        }

        var (success, message, window) = await _interactionService.GetWindowInfoAsync(client_id, cancellationToken);

        var payload = new
        {
            client_id,
            window_info = window
        };

        return BuildResult(success, message, payload);
    }

    [McpServerTool(Name = "game_list_clients", Title = "List Game Clients", ReadOnly = true, Idempotent = true)]
    public async Task<CallToolResult> ListClientsAsync(
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        // Note: This currently returns a single default client's state.
        // Multi-client support would require game API enhancements.
        var (success, message, clients) = await _interactionService.GetDefaultClientStateAsync();

        var payload = new
        {
            client_count = clients?.Count ?? 0,
            clients
        };

        return BuildResult(success, message, payload);
    }

    [McpServerTool(Name = "game_send_key", Title = "Send Key Input")]
    public async Task<CallToolResult> SendKeyAsync(
        string client_id,
        string key,
        int hold_duration_ms = 50,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (string.IsNullOrWhiteSpace(client_id))
        {
            return BuildResult(false, "client_id is required", new { action = "send_key", error_code = "invalid_argument", client_id });
        }

        if (string.IsNullOrWhiteSpace(key))
        {
            return BuildResult(false, "key is required", new { action = "send_key", error_code = "invalid_argument", client_id, key });
        }

        if (hold_duration_ms <= 0)
        {
            return BuildResult(false, "hold_duration_ms must be a positive value", new { action = "send_key", error_code = "out_of_range", client_id, key, hold_duration_ms });
        }

        var (success, message) = await _interactionService.SendKeyAsync(client_id, key, hold_duration_ms, cancellationToken);

        var payload = new
        {
            action = "send_key",
            client_id,
            key,
            hold_duration_ms
        };

        return BuildResult(success, message, payload);
    }

    [McpServerTool(Name = "game_launch", Title = "Launch Game")]
    public async Task<CallToolResult> LaunchAsync(
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var (success, message) = await _interactionService.LaunchGameAsync(cancellationToken);
        return BuildResult(success, message, new { action = "launch" });
    }

    [McpServerTool(Name = "game_restart", Title = "Restart Game")]
    public async Task<CallToolResult> RestartAsync(
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var (success, message) = await _interactionService.RestartGameAsync(cancellationToken);
        return BuildResult(success, message, new { action = "restart" });
    }

    [McpServerTool(Name = "game_screenshot", Title = "Take Screenshot")]
    public async Task<CallToolResult> TakeScreenshotAsync(
        string client_id,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (string.IsNullOrWhiteSpace(client_id))
            return BuildResult(false, "client_id is required", null);

        var (success, message, imageData, mimeType) = await _interactionService.TakeScreenshotAsync(client_id, cancellationToken);

        if (!success || imageData == null)
            return BuildResult(false, message, new { action = "screenshot", client_id });

        byte[] decoded;
        try
        {
            decoded = Convert.FromBase64String(imageData);
        }
        catch (FormatException)
        {
            return BuildResult(false, "screenshot response contained malformed Base64 image data", new { action = "screenshot", client_id });
        }

        var result = new CallToolResult
        {
            IsError = false,
            Content = new List<ContentBlock>
            {
                new TextContentBlock { Text = message },
                ImageContentBlock.FromBytes(decoded, mimeType ?? "image/png")
            }
        };
        return result;
    }

    [McpServerTool(Name = "game_change_stage", Title = "Change Game Stage")]
    public async Task<CallToolResult> ChangeStageAsync(
        string client_id,
        string stage_name,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (string.IsNullOrWhiteSpace(client_id))
            return BuildResult(false, "client_id is required", null);

        if (string.IsNullOrWhiteSpace(stage_name))
            return BuildResult(false, "stage_name is required. Valid values: Startup, Title, Config, SongSelect, SongTransition, Performance, Result", null);

        var (success, message) = await _interactionService.ChangeStageAsync(client_id, stage_name, cancellationToken);
        return BuildResult(success, message, new { action = "change_stage", client_id, stage_name });
    }

    private static CallToolResult BuildResult(bool success, string message, object? payload)
    {
        var result = new CallToolResult
        {
            IsError = !success,
            Content = new List<ContentBlock>
            {
                new TextContentBlock { Text = message }
            }
        };

        if (payload is not null)
        {
            result.StructuredContent = JsonSerializer.SerializeToElement(payload, SerializerOptions);
        }

        return result;
    }
}
