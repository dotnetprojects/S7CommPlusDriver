# DotNetProjects.S7CommPlusDriver

Production-oriented S7CommPlus communication library for Siemens S7-1200/1500 PLCs.

Install from [NuGet](https://www.nuget.org/packages/DotNetProjects.S7CommPlusDriver):

```powershell
dotnet add package DotNetProjects.S7CommPlusDriver
```

Use `S7CommPlusClient` for new applications. It provides async connect, browse, bulk symbol resolution, read, write, alarm, subscription, CPU metadata/control, block and symbol-comment metadata, online block-view, and legitimation operations with request serialization, typed exceptions, connection-state events, reconnect support for read operations, and an explicit write-enable safety gate.

The managed BouncyCastle backend is the default TLS implementation unless `S7CommPlusClientOptions.TlsBackend` is set explicitly. On `net48`, `net8.0`, and `net9.0`, the default `Auto` mode tries TLS first. It uses plaintext for the V2.2 handshake described below and tries HarpoS7-derived legacy challenge authentication after other TLS failures. Select `Tls` to require TLS, `LegacyChallenge` to require challenge authentication, or `Plaintext` to connect directly without encryption. On `net6.0`, the supported modes are `Tls` (the default) and `Plaintext`. .NET Framework 4.8 uses the managed BouncyCastle backend because the native OpenSSL resolver requires modern .NET.

By default BouncyCastle accepts any server certificate. To authenticate the PLC, set `SecurityMode = S7CommPlusSecurityMode.Tls` and configure `ServerCertificateSha256Pin` with the independently verified 32-byte SHA-256 digest of the DER leaf, or use `ServerCertificateValidator` with a copy of the leaf DER. Both checks must pass when configured together. A mismatch, false result or exception aborts the handshake with non-transient `S7Consts.errTlsServerCertificateRejected`. These checks require the BouncyCastle backend. The observed `client.ServerCertificate` can include a rejected certificate. Never trust it without independent verification.

Default connection parameters are exposed through `S7CommPlusDefaults`: ISO-on-TCP port `102`, local TSAP `0x0600`, HMI remote TSAP `SIMATIC-ROOT-HMI`, and engineering remote TSAP `SIMATIC-ROOT-ES`. `S7CommPlusClientOptions.SessionRole` defaults to `S7CommPlusSessionRole.Hmi` for both TLS and legacy challenge connections. Set it to `S7CommPlusSessionRole.EngineeringSystem` only when an engineering-class session is required; such a session can prevent TIA Portal from downloading hardware configuration while the driver remains connected. An explicitly assigned `RemoteTsap` overrides the standard TSAP selected by the role.

## Apple Mobile Transport

On .NET 6+ the default transport uses native BSD sockets on iOS, Mac Catalyst and tvOS. Other platforms retain the managed socket transport. The Apple transport supports the same request-phase timeout updates as the managed transport and suppresses SIGPIPE on disconnected sockets. The default managed Bouncy Castle TLS backend avoids bundling OpenSSL for these connections; explicitly selecting the OpenSSL backend still requires its native libraries.

Legacy session setup falls back to an anonymous user label on platforms where `Environment.UserName` is unsupported. NativeAOT packaging and PLC handshakes must still be validated on a real device.

## Older PLCs / Legacy Challenge Auth

Siemens OMS names the CSI non-TLS mode `SecurityTypeCSI`. This library exposes it as `S7CommPlusSecurityMode.LegacyChallenge`. `Auto` uses plaintext for the S7-1212C (`6ES7 212-1BD30-0XB0`) reporting firmware V2.2 when the PLC explicitly rejects InitSsl and returns a successful CreateObject response without a CSI challenge. This identity is reported before authentication. Select `S7CommPlusSecurityMode.Plaintext` to request plaintext directly, including on `net6.0`.

```csharp
await using var client = new S7CommPlusClient(new S7CommPlusClientOptions
{
    Address = "10.0.98.34",
    SecurityMode = S7CommPlusSecurityMode.LegacyChallenge,
    WriteEnabled = false
});

await client.ConnectAsync();
var cpuInfo = await client.GetCpuInfoAsync();
await client.DisconnectAsync();
```

```csharp
// S7-1200 firmware V2.2 and similar plaintext-only CPUs
await using var client = new S7CommPlusClient(new S7CommPlusClientOptions
{
    Address = "192.168.6.31",
    SecurityMode = S7CommPlusSecurityMode.Plaintext,
    SessionRole = S7CommPlusSessionRole.EngineeringSystem,
    WriteEnabled = false
});
```

Legacy support uses the PLC fingerprint to resolve a Siemens public-key family. Known mappings are S7-1500 (`00`), S7-1200 (`01`), and PLCSIM/VPLC (`03`). The implementation references the `HarpoS7` and `HarpoS7.PublicKeys` NuGet packages for challenge/key/digest primitives on `net48`, `net8.0`, and `net9.0`, while this driver still owns transport, request ordering, timeouts, reconnect behavior, and write protection.

Legacy integrity keys expire even on active connections; ordinary reads do not extend their lifetime. The driver renews them every 25 minutes by default. Use `LegacySessionKeyRefreshEnabled` and `LegacySessionKeyRefreshInterval` to change this behavior. The renewal is an internal session-control exchange, not a PLC tag write, and works while `WriteEnabled` remains `false`.

## Per-operation timeouts

Ordinary requests use `RequestTimeout`, and browse operations use `BrowseTimeout`. The selected timeout applies consistently to the client task, protocol response wait, and live socket timeouts. A caller can override any individual request without changing the client defaults:

```csharp
var tags = await client.ExecuteWithTimeoutAsync(
    TimeSpan.FromMinutes(2),
    cancellationToken => client.GetTagsBySymbolsAsync(symbols, cancellationToken),
    cancellationToken);
```

The override is async-context-local and the configured request timeout is restored afterward. Connection lifecycle and subscription notification waits continue to use their specialized timeout settings.

## Browsing Primitive Arrays

`BrowseAsync()` returns one `VarInfo` for each primitive array instead of allocating an item for every indexed element. `VarInfo.ArrayElementCount` contains the total size and `VarInfo.ArrayDimensions` preserves every declared lower bound and dimension length. Arrays of structures remain expanded so their readable fields are still discoverable.

Arrays of `String`, `Date_And_Time`, and packed `DTL` values support both complete-array and indexed symbolic reads. `DTL` arrays are returned as `PlcTagDTLArray`, including parallel nanosecond and packed-interface-timestamp values.

Use the compatibility option only when individual indexed browse items are required:

```csharp
var elements = await client.BrowseAsync(new S7CommPlusBrowseOptions
{
    ExpandPrimitiveArrayElements = true
});
```

## Browsing the Data-Block Interface Tree

`S7CommPlusSymbolBrowser` browses one level per call along the data-block interface instead of
returning the complete flat symbol catalog. It reads the block list once, caches the interface XML
of the currently browsed data block, and resolves symbolic array bounds through `GetTagBySymbolAsync`:

```csharp
var browser = new S7CommPlusSymbolBrowser(client);
var blocks = await browser.BrowseNodeAsync(null);                  // all data blocks
var members = await browser.BrowseNodeAsync(blocks[0].SymbolPath); // one level below
```

Each `S7CommPlusBrowseNode` reports the declared PLC type name, the S7 soft-datatype (or
`IsStructure`), array/string metadata, child availability, and the accumulated access sequence of
leaf nodes. System types such as `R_TRIG` or `TON_TIME` are not embedded in the interface XML; their
members come from the flat symbol snapshot. Assign `VariableSnapshotProvider` to reuse an
already loaded `BrowseAsync()` snapshot instead of browsing the PLC again. Call `ClearCache()` after a
reconnect or a PLC program change.

## Bulk Symbol Resolution and Comments

`GetTagsBySymbolsAsync(symbols)` resolves a configured tag set with one catalog browse and returns a case-sensitive dictionary of the symbols found. It also resolves fully indexed primitive-array elements from aggregate array metadata. The catalog is retained across reconnects; call `InvalidateSymbolCatalogAsync()` after detecting a PLC program-structure change.

`GetSymbolCommentsAsync(relationId)` loads multilingual engineering comments for one data block or absolute I/Q/M area without downloading block code. Use `S7CommPlusSymbolCommentCatalog.TryGetComments(variable, out comments)` to map a browsed `VarInfo` to its LCID-keyed comments, and cache one returned catalog per relation ID while processing a browse.

## CPU Runtime Status and Control

`GetCpuStateAsync()`, `GetCpuCycleTimeAsync()`, and `GetCpuMemoryUsageAsync()` expose current runtime status. `StartCpuAsync()` and `StopCpuAsync()` change PLC state, require `WriteEnabled = true`, and are never retried automatically.

## Subscriptions

Variable and alarm subscriptions are available through disposable production objects:

```csharp
var tag = await client.GetTagBySymbolAsync("MyDb.MyValue");
await using var subscription = await client.SubscribeTagsAsync(new[] { tag });

subscription.NotificationReceived += (_, e) =>
{
    foreach (var item in e.Notification.Items)
    {
        if (item.IsSuccess)
        {
            Console.WriteLine(item.Tag);
        }
    }
};
```

Subscriptions share the client connection with normal request/response calls. The driver serializes foreground requests on that physical connection and routes notifications by PLC subscription object id, so reads and metadata requests can run while subscriptions are active without creating another PLC connection. Alarm subscriptions use `SubscribeAlarmsAsync(languageId)` and expose `NotificationReceived`, `CommunicationError`, `StateChanged`, and `Completion` in the same way. `SubscribeAlarmsAsync()` without a language id reads the CPU language catalog and explicitly requests its first three languages, avoiding PLCs that reject an empty all-language subscription filter. `GetActiveAlarmsAsync()` without a language id still requests every alarm text language returned by the PLC. The legacy `AlarmTexts` property contains the selected or first CPU language, and `AlarmTextsByLanguage` contains every language returned for that request. The library does not silently open a second PLC connection for alarm snapshots. If you need a live alarm subscription plus an initial active-alarm snapshot on a separate physical connection, create a second `S7CommPlusClient` yourself and pass it to the `SubscribeAlarmsWithSnapshotAsync(snapshotClient, ...)` overload.

## Low-level PLC Trace Jobs

The driver provides raw TIS trace creation, notification attachment, discovery, activation, deactivation, deletion, and
memory-card measurement access. It does not compile trace definitions or decode configuration/result blobs; use
`TiaFileFormat.S7CommPlus` for that high-level API.

```csharp
await using var subscription = await client.OpenTisTraceAsync(new S7CommPlusTisTraceRequest
{
    JobName = "Raw trace",
    RequestBlob = requestBlob,
    TriggerBlob = triggerBlob,
    InterpretationBlob = interpretationBlob,
    LargeBufferSizeUsed = bufferSize,
    ClientData = optionalClientData,
    UseContinuingJob = true
});

var traces = await client.GetInstalledTracesAsync();
var selected = traces.Single(item => item.Reference.Name == "Raw trace");
await using var attached = await client.AttachTisTraceAsync(selected.Reference);

await client.DeactivateTraceAsync(selected.Reference);
await client.ActivateTraceAsync(selected.Reference);
var stored = await client.GetStoredTraceMeasurementsAsync(includeResultData: true);
await client.DeleteTraceAsync(selected.Reference);
```

`OpenTisTraceAsync` installs and activates the PLC job by default. Pass
`new S7CommPlusSubscriptionOptions { ActivateTisTraceOnCreate = false }` to install it inactive, then call
`ActivateTraceAsync(subscription.TraceReference)` explicitly when ready. Disposing either subscription detaches locally but does not
remove or deactivate the job. Trace mutation and deletion require `WriteEnabled = true`; discovery and attachment do
not. Result buffers are opt-in through `S7CommPlusTraceQueryOptions.IncludeResultData`. Use notification
`IsCompleted` to distinguish a finished recording from an allocated pretrigger buffer.

## Configured Alarm Classes

Read class names directly from the PLC's downloaded block engineering metadata:

```csharp
var classes = (await client.GetAlarmClassesAsync()).ToDictionary(c => c.Id);
var alarms = await client.GetActiveAlarmsAsync();
foreach (var alarm in alarms)
{
    classes.TryGetValue(alarm.HmiInfo.AlarmClass, out var alarmClass);
    Console.WriteLine($"Class {alarm.HmiInfo.AlarmClass}: {alarmClass?.Name ?? "unknown"}, " +
        $"message priority {alarm.HmiInfo.Priority}, class priority {alarmClass?.Priority}");
}
```

`S7CommPlusAlarmClass` includes the configured name, optional class priority and acknowledgement
requirement, and downloaded display/short names keyed by LCID. Message priority and class priority
are separate values; neither overwrites the other.

`SubscribeAlarmsAsync` reads this metadata once before creating each subscription and sets
`alarm.AlarmClassName` on incoming alarms, including buffered notifications.
`SubscribeAlarmsWithSnapshotAsync` applies the same names to its initial `ActiveAlarms` snapshot.
After a successful metadata read, missing standard class IDs 33 and 34 resolve to the canonical
names `Acknowledgement` and `No Acknowledgement`. Returned metadata takes precedence. Editable
display names such as `A`/`NA` are not inferred. Other absent IDs remain empty.
If the optional metadata read fails, all class names remain `string.Empty` and subscription
creation continues. Caller cancellation is still honored. Standalone
`GetActiveAlarmsAsync` does not fetch a class catalog; use the explicit lookup above for those results.

This is a separate read of block attribute 7853 (alarm description), whose first sparse wire entry
contains UTF-8 `AlarmClassList` XML. It does not require activating an alarm subscription or TIA
Portal. Only definitions present in downloaded program blocks are returned. System classes and
unused classes may be absent; an empty result does not establish that no classes exist. No default
names are invented. Identical definitions are merged, including translations; conflicting definitions
for one ID or malformed XML produce an invalid-PDU error. The catalog is read afresh on each call.

## PLC Text Lists for Alarms

Alarm text payloads can contain TIA-style text-list placeholders such as `@2%t#519K@`. Load the PLC text-list catalog and pass it to the alarm APIs to resolve those placeholders, including nested system-diagnostic text-list references:

```csharp
var textLists = await client.GetTextListsAsync(); // all CPU LCIDs + language-independent system lists
var alarms = await client.GetActiveAlarmsAsync(1031, textLists);

await using var alarmSubscription = await client.SubscribeAlarmsAsync(1031, textLists);
```

Use `GetTextListsAsync(new[] { 1031, 2057 })` when only selected LCIDs are needed. The catalog remains one API, but each `S7CommPlusTextList` has `TextListType` (`User`, `System`, or `Unknown`) so applications can filter or display the same distinction shown by engineering tools. The online PLC payload does not carry the exact engineering project object kind, so classification follows Siemens runtime list-id conventions; placeholder resolution still uses both user and system lists.

Associated-value placeholders are formatted too. `@2W%d@` means the second associated value, read as a `WORD`, displayed as signed decimal.

Each `S7CommPlusAlarm` exposes `SourceRelationId` and `SourceAlarmId`, decoded from `CpuAlarmId`. For PLC program alarms, `SourceRelationId` can be matched with a separately built online block/catalog model to find the source block.

Communication limits are exposed through `GetCommunicationResourcesAsync()`, including max read/write batch sizes, available PLC subscription slots, and subscription memory.

For large reads, `S7CommPlusClientOptions.ReadPipelineDepth = 2` can overlap two
requests on one connection. The default is `1` (sequential), with supported depths
from `1` through `16`. Benchmark the target CPU before increasing it; older CPUs
can be faster at depth one. After connecting, `GetCommunicationResourcesAsync()`
refreshes negotiated item limits, including conservative legacy fallback limits.
The pipeline preserves caller result order, validates response identifiers, routes
notifications, and closes the connection on transport/validation failure so pending
responses cannot contaminate the next operation. This setting applies to reads;
other operations retain their existing serialization and write safety gates.

## Block Metadata and Online View

Block metadata is available through `BrowseBlocksAsync()`, `GetPlcStructureXmlAsync()`, `BrowseBlockStructureAsync()`, and `GetBlockContentAsync(relid)`.

`GetBlockContentsAsync(relationIds)` uses `BrowseTimeout` for the whole batch and
restores `RequestTimeout` afterward. It reads one to sixteen distinct blocks with bounded
multi-variable requests on the same serialized connection. It preserves individual
read fallback for unsupported attributes. Set `sourceOnly: true` for source conversion
to reuse browsed headers and omit compiled binary fields; the default returns full
block content. DB type information is read together and resolved through the shared
type cache. Read PLC structure metadata first to obtain UDT headers and explicit
`IsFailsafeCompliant` information when the CPU provides it.

Advanced block-watch scenarios can use `OpenBlockOnlineViewAsync()` with a caller-provided `S7CommPlusTisWatchRequest`; the returned `S7CommPlusTisWatchSubscription` exposes parsed watch notifications and follows the same disposable subscription lifecycle.

## Driver failures and process isolation

Dispose clients and subscriptions when shutting down or replacing them. Protocol sessions dispose their internal transport clients on disconnect and before replacement. Finalizers release only native resources; they never inspect or join threads or dispose managed transports. This addresses KCC-2134, where repeated reconnects left internal clients for finalization and `Thread.IsAlive` threw on the GC finalizer thread, terminating the host process.

Managed exceptions from the receive loop, TLS reader error callbacks, and legacy session-key refresh timer are contained at their background entry points. Receive failures use the existing receive-error path; the low-level `S7Client.LastErrorDetail` retains diagnostic context. TLS key-log file errors also remain inside the native callback. Normal shutdown stops the receive thread before releasing its TLS resources; a timed-out shutdown defers that release until the thread exits.

Callers must still handle failed or cancelled API tasks. In-process exception handling cannot guarantee survival of native memory corruption, stack overflow, or other fatal runtime failures. Applications requiring isolation from such driver failures should run PLC communication in a separate worker process, exchange requests and results over IPC, and supervise/restart that worker. This library does not introduce a worker process automatically.
