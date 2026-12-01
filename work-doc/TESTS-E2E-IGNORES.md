# Ignored Blazor end-to-end tests

State as of 26 November 2026. Two methods of `tests/Wpflow.Blazor.E2E` carry a `Skip` attribute, to be removed once the cause is fixed.

Configuration where the failures were observed: Edge 158 (`WPFLOW_BROWSER_CHANNEL=msedge`, Chrome absent), Playwright .NET 1.49.0, only the ASP.NET 10 runtime installed (`DOTNET_ROLL_FORWARD=Major`, `WPFLOW_SERVER_DEMO_TFM=net10.0`). **Neither Chrome nor .NET 8 has been tried.** `Skip` nevertheless applies to all configurations.

Before these attributes: 365 passes and 8 failures out of 373, the same on `main` with or without the fix of the controlled mode in progress at the time.

## 1. PNG export: the Playwright driver stops

Ignored test: `BrowserTests.The_png_export_downloads_a_real_image` (inherited by `ServerBrowserTests` **and** `WasmBrowserTests`).

**Symptom.** This test passes, then the 6 following tests of `ServerBrowserTests` fail with `TargetClosedException : Process exited`. In Wasm, it used to run last: no test followed it.

**Cause.** During a download, Edge opens a second target of type `page`, with no URL. When the context is closed (`PagesTest.DisposeAsync`), the Playwright Node driver throws an unhandled rejection and stops:

```
TargetClosedError: Target page, context or browser has been closed
    at FrameSession.dispose (.playwright/package/lib/server/chromium/crPage.js:497)
```

The trace of the second target and the rejection were obtained with a Node script on a minimal page, without wpflow (download of a text file, `DEBUG=pw:protocol`). In this script, when the rejection is ignored, Edge remains usable: it is the driver that falls over, not the browser.

**Verification.** Without closing any context any more, the 18 tests of `ServerBrowserTests` pass, export included.

**Lost coverage.** The PNG export of the demo (file `graphe.png`, PNG signature, more than 8000 bytes), in Server and in WebAssembly.

**Leads.**
- A more recent version of Playwright (not tried: nothing says it fixes the problem).
- Isolate this test with its own driver and tolerate the error on closing (not tried).
- Do not keep "stop closing the contexts": it only served to prove the cause.

## 2. Network cut: Blazor 10 reconnection window

Ignored test: `ServerNetworkTests.The_view_survives_a_lost_connection` (2 cases: at rest and during a drag).

**Symptom.** A 20 s timeout exceeded while waiting for `#components-reconnect-modal`, found but judged invisible.

**Cause.** Blazor 10 displays its reconnection interface in the shadow DOM of this element. The host has a zero height; the visible veil is `.components-reconnect-overlay.components-reconnect-visible`, inside it.

**Verification.** With the selector below, the 5 tests of `ServerNetworkTests` pass, circuit resumption included:

```csharp
var modal = page.Locator("#components-reconnect-modal .components-reconnect-visible");
```

**Lost coverage.** The resumption of the Blazor Server circuit after a cut, including in the middle of a drag.

**Lead.** This selector alone only targets the Blazor 10 interface. The fix must also accept that of Blazor 8 (the host element itself) and be verified with this runtime.
