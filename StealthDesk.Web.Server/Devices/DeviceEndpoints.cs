using System.Net.Http.Headers;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Options;
using StealthDesk.Contracts.Devices;
using StealthDesk.Contracts.Permissions;
using StealthDesk.Contracts.RemoteControl;
using StealthDesk.Web.Server.Gateway;
using StealthDesk.Web.Server.Logging;
using StealthDesk.Web.Server.Permissions;
using StealthDesk.Web.Server.RemoteControl;

namespace StealthDesk.Web.Server.Devices;

public static class DeviceEndpoints
{
  // The list holds only the devices the caller may read. A device they may not read answers 404, like one that
  // doesn't exist, so asking can't reveal that it does.
  public static IEndpointRouteBuilder MapDeviceEndpoints(this IEndpointRouteBuilder endpoints)
  {
    var devices = endpoints.MapGroup(string.Empty).RequireAuthorization().ChecksPermission(PermissionNames.DeviceRead);

    devices.MapGet(Routes.Devices, async (ClaimsPrincipal user, IDeviceAccess access, StealthDeskDb db, CancellationToken cancellationToken) =>
    {
      var scope = await access.ForAsync(user, cancellationToken);
      var devices = await scope.Apply(db.Devices.AsNoTracking().Include(x => x.GroupMemberships))
        .OrderBy(x => x.Name)
        .ToListAsync(cancellationToken);

      return devices.Select(ToSummary);
    });

    devices.MapGet($"{Routes.Devices}/{{id:guid}}", async (
      Guid id,
      ClaimsPrincipal user,
      IAuthorizationService authorization,
      StealthDeskDb db,
      CancellationToken cancellationToken) =>
    {
      var device = await db.Devices.AsNoTracking().Include(x => x.GroupMemberships).FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
      if (device is null || !(await authorization.AuthorizeAsync(user, device, PermissionPolicies.For(PermissionNames.DeviceRead))).Succeeded)
      {
        return Results.NotFound();
      }

      return Results.Ok(ToSummary(device));
    });

    endpoints.MapGet($"{Routes.Devices}/{{id:guid}}/desktop-preview", async (
      Guid id,
      ClaimsPrincipal user,
      IAuthorizationService authorization,
      IOptions<RemoteControlOptions> options,
      IAgentCalls agents,
      StealthDeskDb db,
      CancellationToken cancellationToken) =>
    {
      // Never why it's missing: not found, no permission and the feature turned off all answer the same.
      if (!options.Value.EnableDesktopPreview)
      {
        return Results.NotFound();
      }

      var device = await db.Devices.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
      if (device is null || !(await authorization.AuthorizeAsync(user, device, PermissionPolicies.For(PermissionNames.DeviceDesktopPreviewRead))).Succeeded)
      {
        return Results.NotFound();
      }

      var preview = await agents.CallAsync(device.Id, (agent, token) => agent.GetDesktopPreview(token), cancellationToken);
      if (!preview.Accepted)
      {
        return Results.NotFound();
      }

      return Results.Bytes(preview.Value!.Image, preview.Value.Encoding == ImageEncoding.Png ? "image/png" : "image/jpeg");
    }).RequireAuthorization().ChecksPermission(PermissionNames.DeviceDesktopPreviewRead);

    endpoints.MapGet($"{Routes.Devices}/{{id:guid}}/files", async (
      Guid id,
      string? path,
      ClaimsPrincipal user,
      IAuthorizationService authorization,
      IAgentCalls agents,
      StealthDeskDb db,
      CancellationToken cancellationToken) =>
    {
      var device = await db.Devices.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
      if (device is null || !(await authorization.AuthorizeAsync(user, device, PermissionPolicies.For(PermissionNames.DeviceFileManagerRead))).Succeeded)
      {
        return Results.NotFound();
      }

      var listing = await agents.CallAsync(device.Id, (agent, token) => agent.ListDirectory(path ?? string.Empty, token), cancellationToken);
      if (!listing.Accepted)
      {
        return Results.NotFound();
      }

      return Results.Ok(listing.Value);
    }).RequireAuthorization().ChecksPermission(PermissionNames.DeviceFileManagerRead);

    endpoints.MapGet($"{Routes.Devices}/{{id:guid}}/files/download", async (
      Guid id,
      string path,
      ClaimsPrincipal user,
      IAuthorizationService authorization,
      IAgentCalls agents,
      IFileTransfers transfers,
      IOptions<FileManagerOptions> options,
      StealthDeskDb db,
      HttpContext httpContext,
      ILoggerFactory loggerFactory,
      CancellationToken cancellationToken) =>
    {
      var logger = loggerFactory.CreateLogger("StealthDesk.Web.Server.Devices.FileDownload");
      logger.LogInformation("Download requested: device {DeviceId}, path {Path}.", id, LogText.Clean(path));

      var device = await db.Devices.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
      if (device is null || !(await authorization.AuthorizeAsync(user, device, PermissionPolicies.For(PermissionNames.DeviceFileManagerRead))).Succeeded)
      {
        logger.LogInformation("Download refused: device {DeviceId} not found or not permitted.", id);
        return Results.NotFound();
      }

      // Begun before asking the agent: its bytes can start arriving on another connection before this call returns.
      var transferId = Guid.NewGuid();
      using var transfer = transfers.Begin(transferId);
      var info = await agents.CallAsync(device.Id, (agent, token) => agent.StartFileDownload(transferId, path, token), cancellationToken);
      logger.LogInformation(
        "Download agent reply for {TransferId}: accepted={Accepted}, exists={Exists}, size={Size}, error={Error}.",
        transferId, info.Accepted, info.Value?.Exists, info.Value?.SizeBytes, info.Error);
      if (!info.Accepted)
      {
        // The agent refused the call or didn't answer in time; that's a gateway problem, not a missing file. (A 404
        // here used to be indistinguishable from a real not-found, and a slow folder zip looked like one.)
        return Results.StatusCode(StatusCodes.Status502BadGateway);
      }

      if (!info.Value!.Exists)
      {
        return Results.NotFound();
      }

      var limit = options.Value.MaxDownloadSizeBytes;
      if (info.Value.SizeBytes is long knownSize && knownSize > limit)
      {
        return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
      }

      var response = httpContext.Response;
      response.ContentType = "application/octet-stream";
      response.Headers.ContentDisposition =
        new ContentDispositionHeaderValue("attachment") { FileNameStar = info.Value.FileName }.ToString();

      // A folder's zip has no size up front, so the limit is enforced as the bytes stream. Checked before each write:
      // the first chunk over the limit can still answer 413; once the response has started, the stream is just cut,
      // and disposing the transfer stops the device zipping any further.
      var enforceWhileStreaming = info.Value.SizeBytes is null;
      var streamed = 0L;
      try
      {
        await foreach (var chunk in transfer.ReadChunks(cancellationToken))
        {
          if (enforceWhileStreaming)
          {
            streamed += chunk.Length;
            if (streamed > limit)
            {
              if (!response.HasStarted)
              {
                return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
              }

              logger.LogWarning("Download {TransferId} passed the size limit mid-stream; cutting it off.", transferId);
              break;
            }
          }

          await response.Body.WriteAsync(chunk, cancellationToken);
        }
      }
      catch (TimeoutException) when (!response.HasStarted)
      {
        logger.LogWarning("Download {TransferId} timed out waiting for the device.", transferId);
        return Results.StatusCode(StatusCodes.Status504GatewayTimeout);
      }
      catch (Exception ex) when (!response.HasStarted)
      {
        // The agent accepted the download but failed while actually reading the file (e.g. a locked system file).
        logger.LogWarning(ex, "Download {TransferId} failed while reading the file.", transferId);
        return Results.StatusCode(StatusCodes.Status502BadGateway);
      }
      catch (Exception ex)
      {
        // Headers (and maybe some bytes) already went out: nothing left to answer with but to end the connection.
        logger.LogWarning(ex, "Download {TransferId} failed after the response had already started.", transferId);
        throw;
      }

      return Results.Empty;
    }).RequireAuthorization().ChecksPermission(PermissionNames.DeviceFileManagerRead);

    endpoints.MapPost($"{Routes.Devices}/{{id:guid}}/files/upload", async (
      Guid id,
      string path,
      string fileName,
      bool overwrite,
      ClaimsPrincipal user,
      IAuthorizationService authorization,
      IAgentCalls agents,
      IFileTransfers transfers,
      IOptions<FileManagerOptions> fileManagerOptions,
      IOptions<GatewayOptions> gatewayOptions,
      StealthDeskDb db,
      HttpContext httpContext,
      CancellationToken cancellationToken) =>
    {
      var device = await db.Devices.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
      if (device is null || !(await authorization.AuthorizeAsync(user, device, PermissionPolicies.For(PermissionNames.DeviceFileManagerWrite))).Succeeded)
      {
        return Results.NotFound();
      }

      var maxSize = fileManagerOptions.Value.MaxUploadSizeBytes;
      if (maxSize > 0 && httpContext.Request.ContentLength is { } declaredLength && declaredLength > maxSize)
      {
        return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
      }

      // Kestrel's own default (30,000,000 bytes) would cut the body off before this setting is ever consulted;
      // raise it to match. Read-only for HTTP/2 and HTTP/3, which enforce Kestrel's configured default instead.
      var sizeFeature = httpContext.Features.Get<IHttpMaxRequestBodySizeFeature>();
      if (sizeFeature is { IsReadOnly: false })
      {
        sizeFeature.MaxRequestBodySize = maxSize > 0 ? maxSize : null;
      }

      // Begun, and fed, before asking the agent: its own bytes can start arriving on another connection before
      // this call returns, same as a download.
      var transferId = Guid.NewGuid();
      using var transfer = transfers.Begin(transferId);
      var pump = PumpUploadAsync(httpContext.Request.Body, transfer, maxSize, cancellationToken);

      var accepted = await agents.CallAsync(device.Id, (agent, token) => agent.StartFileUpload(transferId, path, fileName, overwrite, token), cancellationToken);
      if (!accepted.Accepted)
      {
        return Results.Problem(accepted.Error, statusCode: StatusCodes.Status409Conflict);
      }

      // The agent may report a failure (a bad name, a full disk, access denied) without ever pulling the whole body.
      // Wait for the body pump or the agent's outcome, whichever comes first: if the agent reports first, return that
      // at once instead of waiting on a pump a full channel has blocked until the browser gives up. Disposing the
      // transfer at the end of this scope cancels any write still blocked in the pump.
      using var reportWait = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
      reportWait.CancelAfter(gatewayOptions.Value.AgentCallTimeout);
      try
      {
        var outcome = transfer.Outcome;
        if (await Task.WhenAny(pump, outcome) == pump)
        {
          // A streamed upload carries no Content-Length, so the up-front check above can't catch it; the pump is where
          // an over-limit body is stopped. Answer 413 at once rather than wait on an agent whose pull is already failing.
          if (!await pump)
          {
            return Results.Problem("The file is larger than the server allows.", statusCode: StatusCodes.Status413PayloadTooLarge);
          }

          // Every byte is through (or the body failed); let the agent finish writing to disk and report.
          await outcome.WaitAsync(reportWait.Token);
        }

        var error = await outcome;
        return error is null ? Results.Ok() : Results.Problem(error, statusCode: StatusCodes.Status502BadGateway);
      }
      catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
      {
        return Results.StatusCode(StatusCodes.Status504GatewayTimeout);
      }
    }).RequireAuthorization().ChecksPermission(PermissionNames.DeviceFileManagerWrite);

    endpoints.MapPost($"{Routes.Devices}/{{id:guid}}/files/directories", async (
      Guid id,
      string path,
      string name,
      ClaimsPrincipal user,
      IAuthorizationService authorization,
      IAgentCalls agents,
      StealthDeskDb db,
      CancellationToken cancellationToken) =>
    {
      var device = await db.Devices.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
      if (device is null || !(await authorization.AuthorizeAsync(user, device, PermissionPolicies.For(PermissionNames.DeviceFileManagerWrite))).Succeeded)
      {
        return Results.NotFound();
      }

      var created = await agents.CallAsync(device.Id, (agent, token) => agent.CreateDirectory(path, name, token), cancellationToken);
      if (!created.Accepted)
      {
        return Results.Problem(created.Error, statusCode: StatusCodes.Status409Conflict);
      }

      return Results.Ok();
    }).RequireAuthorization().ChecksPermission(PermissionNames.DeviceFileManagerWrite);

    endpoints.MapDelete($"{Routes.Devices}/{{id:guid}}/files", async (
      Guid id,
      string path,
      ClaimsPrincipal user,
      IAuthorizationService authorization,
      IAgentCalls agents,
      StealthDeskDb db,
      CancellationToken cancellationToken) =>
    {
      var device = await db.Devices.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
      if (device is null || !(await authorization.AuthorizeAsync(user, device, PermissionPolicies.For(PermissionNames.DeviceFileManagerWrite))).Succeeded)
      {
        return Results.NotFound();
      }

      var deleted = await agents.CallAsync(device.Id, (agent, token) => agent.DeleteEntry(path, token), cancellationToken);
      if (!deleted.Accepted)
      {
        return Results.Problem(deleted.Error, statusCode: StatusCodes.Status409Conflict);
      }

      return Results.Ok();
    }).RequireAuthorization().ChecksPermission(PermissionNames.DeviceFileManagerWrite);

    endpoints.MapPost($"{Routes.Devices}/{{id:guid}}/power", async (
      Guid id,
      PowerAction action,
      ClaimsPrincipal user,
      IAuthorizationService authorization,
      IAgentCalls agents,
      StealthDeskDb db,
      CancellationToken cancellationToken) =>
    {
      var device = await db.Devices.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
      if (device is null || !(await authorization.AuthorizeAsync(user, device, PermissionPolicies.For(PermissionNames.DevicePowerManage))).Succeeded)
      {
        return Results.NotFound();
      }

      var changed = await agents.CallAsync(device.Id, (agent, token) => agent.ChangePowerState(action, token), cancellationToken);
      if (!changed.Accepted)
      {
        return Results.Problem(changed.Error, statusCode: StatusCodes.Status409Conflict);
      }

      return Results.Ok();
    }).RequireAuthorization().ChecksPermission(PermissionNames.DevicePowerManage);

    endpoints.MapPost($"{Routes.Devices}/{{id:guid}}/update/retry", async (
      Guid id,
      ClaimsPrincipal user,
      IAuthorizationService authorization,
      IAgentCalls agents,
      StealthDeskDb db,
      CancellationToken cancellationToken) =>
    {
      var device = await db.Devices.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
      if (device is null || !(await authorization.AuthorizeAsync(user, device, PermissionPolicies.For(PermissionNames.DeviceUpdateManage))).Succeeded)
      {
        return Results.NotFound();
      }

      var asked = await agents.CallAsync(device.Id, (agent, token) => agent.RetryUpdate(token), cancellationToken);
      if (!asked.Accepted)
      {
        return Results.Problem(asked.Error, statusCode: StatusCodes.Status409Conflict);
      }

      return Results.Ok();
    }).RequireAuthorization().ChecksPermission(PermissionNames.DeviceUpdateManage);

    endpoints.MapPost($"{Routes.Devices}/{{id:guid}}/wake", async (
      Guid id,
      ClaimsPrincipal user,
      IAuthorizationService authorization,
      IAgentCalls agents,
      StealthDeskDb db,
      CancellationToken cancellationToken) =>
    {
      var device = await db.Devices.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
      if (device is null || !(await authorization.AuthorizeAsync(user, device, PermissionPolicies.For(PermissionNames.DeviceWakeSend))).Succeeded)
      {
        return Results.NotFound();
      }

      if (device.MacAddresses.Length == 0)
      {
        return Results.Problem("The device has no known MAC address.", statusCode: StatusCodes.Status409Conflict);
      }

      if (device.PublicIpV4.Length == 0)
      {
        return Results.Problem("The device's public address isn't known.", statusCode: StatusCodes.Status409Conflict);
      }

      // The target is offline, so some other online device sharing its public address is asked to broadcast the
      // packet onto the network instead; one of them should be on the same local network as the target.
      var neighbors = await db.Devices.AsNoTracking()
        .Where(x => x.TenantId == device.TenantId && x.Id != device.Id && x.IsOnline && x.PublicIpV4 == device.PublicIpV4)
        .Select(x => x.Id)
        .ToListAsync(cancellationToken);

      if (neighbors.Count == 0)
      {
        return Results.Problem("No other device is online on the same network to send the wake packet.", statusCode: StatusCodes.Status409Conflict);
      }

      // Every neighbor is asked at once, each in a single call carrying all of the target's MAC addresses. One
      // neighbor that never answers then costs one timeout for the whole request, not one per neighbor per MAC.
      var macAddresses = device.MacAddresses;
      var sent = await agents.AnyAcceptsAsync(neighbors, (agent, token) => agent.SendWakePacket(macAddresses, token), cancellationToken);

      if (!sent)
      {
        return Results.Problem("No online device on the same network could send the wake packet.", statusCode: StatusCodes.Status409Conflict);
      }

      return Results.Ok();
    }).RequireAuthorization().ChecksPermission(PermissionNames.DeviceWakeSend);

    endpoints.MapGet($"{Routes.Devices}/{{id:guid}}/logs", async (
      Guid id,
      ClaimsPrincipal user,
      IAuthorizationService authorization,
      IAgentCalls agents,
      StealthDeskDb db,
      CancellationToken cancellationToken) =>
    {
      var device = await db.Devices.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
      if (device is null || !(await authorization.AuthorizeAsync(user, device, PermissionPolicies.For(PermissionNames.DeviceLogsRead))).Succeeded)
      {
        return Results.NotFound();
      }

      var listing = await agents.CallAsync(device.Id, (agent, token) => agent.ListLogFiles(token), cancellationToken);
      if (!listing.Accepted)
      {
        return Results.NotFound();
      }

      return Results.Ok(listing.Value);
    }).RequireAuthorization().ChecksPermission(PermissionNames.DeviceLogsRead);

    endpoints.MapGet($"{Routes.Devices}/{{id:guid}}/logs/download", async (
      Guid id,
      string fileName,
      ClaimsPrincipal user,
      IAuthorizationService authorization,
      IAgentCalls agents,
      IFileTransfers transfers,
      StealthDeskDb db,
      HttpContext httpContext,
      CancellationToken cancellationToken) =>
    {
      var device = await db.Devices.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
      if (device is null || !(await authorization.AuthorizeAsync(user, device, PermissionPolicies.For(PermissionNames.DeviceLogsRead))).Succeeded)
      {
        return Results.NotFound();
      }

      // Begun before asking the agent: its bytes can start arriving on another connection before this call returns.
      var transferId = Guid.NewGuid();
      using var transfer = transfers.Begin(transferId);
      var info = await agents.CallAsync(device.Id, (agent, token) => agent.StartLogFileDownload(transferId, fileName, token), cancellationToken);
      if (!info.Accepted || !info.Value!.Exists)
      {
        return Results.NotFound();
      }

      var response = httpContext.Response;
      response.ContentType = "text/plain";
      response.Headers.ContentDisposition =
        new ContentDispositionHeaderValue("attachment") { FileNameStar = info.Value.FileName }.ToString();

      try
      {
        await foreach (var chunk in transfer.ReadChunks(cancellationToken))
        {
          await response.Body.WriteAsync(chunk, cancellationToken);
        }
      }
      catch (TimeoutException) when (!response.HasStarted)
      {
        return Results.StatusCode(StatusCodes.Status504GatewayTimeout);
      }
      catch (Exception) when (!response.HasStarted)
      {
        return Results.StatusCode(StatusCodes.Status502BadGateway);
      }

      return Results.Empty;
    }).RequireAuthorization().ChecksPermission(PermissionNames.DeviceLogsRead);

    return endpoints;
  }

  /// <summary>
  /// Feeds the request body into <paramref name="transfer"/> a chunk at a time, for the agent to pull. Ends the
  /// transfer the moment the body does (success, a size violation, or a read failure), and never blocks forever
  /// on a refused or abandoned transfer: writing is cancelled the moment <paramref name="transfer"/> is disposed.
  /// </summary>
  // Feeds the request body into the transfer. Returns false when the body ran past the size limit, so the caller can
  // answer 413 at once; true when it finished (or failed for another reason, which the agent's own report surfaces).
  private static async Task<bool> PumpUploadAsync(Stream body, FileTransferSink transfer, long maxSize, CancellationToken cancellationToken)
  {
    using var writeLimit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, transfer.Done);
    var buffer = new byte[64 * 1024];
    long total = 0;
    try
    {
      int read;
      while ((read = await body.ReadAsync(buffer, cancellationToken)) > 0)
      {
        total += read;
        if (maxSize > 0 && total > maxSize)
        {
          transfer.Writer.TryComplete(new InvalidOperationException("The upload is larger than the server's transfer limit."));
          return false;
        }

        await transfer.Writer.WriteAsync(buffer[..read], writeLimit.Token);
      }

      transfer.Writer.TryComplete();
    }
    catch (Exception ex)
    {
      transfer.Writer.TryComplete(ex);
    }

    return true;
  }

  // The build hands out an agent whose version matches this server's, so an older agent is behind.
  private static readonly Version ServerAgentVersion = AgentVersion.Normalize(typeof(DeviceEndpoints).Assembly.GetName().Version?.ToString());

  public static DeviceSummary ToSummary(DeviceRecord device) => new()
  {
    Id = device.Id,
    TenantId = device.TenantId,
    Name = device.Name,
    Alias = device.Alias,
    DnsName = device.DnsName,
    AgentVersion = device.AgentVersion,
    Platform = device.Platform,
    OsDescription = device.OsDescription,
    OsArchitecture = device.OsArchitecture,
    Is64BitOs = device.Is64BitOs,
    CpuCores = device.CpuCores,
    CpuLoad = device.CpuLoad,
    MemoryTotalGb = device.MemoryTotalGb,
    MemoryUsedGb = device.MemoryUsedGb,
    StorageTotalGb = device.StorageTotalGb,
    StorageUsedGb = device.StorageUsedGb,
    LoggedOnUsers = device.LoggedOnUsers,
    MacAddresses = device.MacAddresses,
    LocalIpV4 = device.LocalIpV4,
    LocalIpV6 = device.LocalIpV6,
    PublicIpV4 = device.PublicIpV4,
    PublicIpV6 = device.PublicIpV6,
    Disks = device.Disks,
    IsOnline = device.IsOnline,
    LastSeen = device.LastSeen,
    FailedUpdate = device.FailedUpdateVersion is { } failedVersion && device.FailedUpdateAt is { } failedAt
      ? new UpdateFailure { Version = failedVersion, Reason = device.FailedUpdateReason ?? string.Empty, At = failedAt }
      : null,
    IsOutdated = AgentVersion.Normalize(device.AgentVersion) is var agent && agent > new Version(0, 0, 0) && agent < ServerAgentVersion,
    GroupIds = [.. device.GroupMemberships.Select(x => x.DeviceGroupId).Order()],
  };
}
