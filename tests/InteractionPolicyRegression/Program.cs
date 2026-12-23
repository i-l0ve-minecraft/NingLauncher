using System.Buffers.Binary;
using System.Net.Http;
using NingLauncher.Helpers;
using NingLauncher.Services;

int passed = 0;
void Check(string name, bool value) { if (!value) throw new Exception(name); Console.WriteLine("PASS " + name); passed++; }
Check("center has no tilt", TiltPolicy.Angles(50, 50, 100, 100) == (0, 0));
Check("top has vertical tilt", TiltPolicy.Angles(50, 0, 100, 100) == (8, 0));
Check("bottom has opposite vertical tilt", TiltPolicy.Angles(50, 100, 100, 100) == (-8, 0));
Check("left has horizontal tilt", TiltPolicy.Angles(0, 50, 100, 100) == (0, -8));
Check("right has horizontal tilt", TiltPolicy.Angles(100, 50, 100, 100) == (0, 8));
Check("corners combine axes", TiltPolicy.Angles(0, 0, 100, 100) == (8, -8));
Check("out of bounds is clamped", TiltPolicy.Angles(-200, 300, 100, 100) == (-8, -8));
Check("unmeasured cards are flat", TiltPolicy.Angles(2, 3, 0, 0) == (0, 0));
Check("smoothing approaches without overshoot", TiltPolicy.Approach(0, 8, .016) is > 0 and < 8);
Check("negative time does not move", TiltPolicy.Approach(2, 8, -1) == 2);
Check("long pauses are bounded", TiltPolicy.Approach(0, 8, 20) == TiltPolicy.Approach(0, 8, .05));
Check("wheel honors line count", ScrollPolicy.Target(200, 120, 3, 500, 1000) == 152);
Check("wheel moves down", ScrollPolicy.Target(200, -120, 3, 500, 1000) == 248);
Check("high-resolution wheel keeps fractions", ScrollPolicy.Target(200, -30, 3, 500, 1000) == 212);
Check("fast wheel accumulates target", ScrollPolicy.Target(248, -120, 3, 500, 1000) == 296);
Check("top clamp", ScrollPolicy.Target(12, 120, 3, 500, 1000) == 0);
Check("bottom clamp", ScrollPolicy.Target(980, -120, 3, 500, 1000) == 1000);
Check("empty viewport", ScrollPolicy.Target(0, -120, 3, 500, 0) == 0);
Check("page-scroll preference", ScrollPolicy.Target(100, -120, -1, 500, 1000) == 600);
Check("disabled wheel preference", ScrollPolicy.Target(100, -120, 0, 500, 1000) == 100);
Check("top can bubble upward", !ScrollPolicy.CanMove(120, 0, 1000));
Check("bottom can bubble downward", !ScrollPolicy.CanMove(-120, 1000, 1000));
Check("mid-list consumes wheel", ScrollPolicy.CanMove(-120, 200, 1000) && ScrollPolicy.CanMove(120, 200, 1000));
// Offline fixture: complete 64x64 transparent PNG, not a real player's skin.
var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAEAAAABACAYAAACqaXHeAAAAJ0lEQVR4nO3BAQ0AAADCoPdPbQ43oAAAAAAAAAAAAAAAAAAAAIB3A0BAAAGP8slRAAAAAElFTkSuQmCC");
foreach (bool slim in new[] { false, true })
{
    using var req = SkinUploadRequest.Create("offline-fixture-token", png, slim);
    Check("POST instead of rejected PUT", req.Method == HttpMethod.Post);
    Check("official HTTPS endpoint", req.RequestUri?.AbsoluteUri == "https://api.minecraftservices.com/minecraft/profile/skins");
    Check("bearer token is a header", req.Headers.Authorization?.Scheme == "Bearer" && req.Headers.Authorization.Parameter == "offline-fixture-token");
    Check("multipart body", req.Content is MultipartFormDataContent);
    var parts = ((MultipartFormDataContent)req.Content!).ToList();
    Check("two named fields", parts.Count == 2 && parts[0].Headers.ContentDisposition?.Name?.Trim('"') == "variant" && parts[1].Headers.ContentDisposition?.Name?.Trim('"') == "file");
    Check("classic or slim variant", await parts[0].ReadAsStringAsync() == (slim ? "slim" : "classic"));
    Check("raw PNG bytes unchanged", (await parts[1].ReadAsByteArrayAsync()).SequenceEqual(png));
    Check("PNG content type and filename", parts[1].Headers.ContentType?.MediaType == "image/png" && parts[1].Headers.ContentDisposition?.FileName?.Trim('"') == "skin.png");
    string body = await req.Content.ReadAsStringAsync();
    Check("no JSON data URL or token in body", !body.Contains("data:image") && !body.Contains("offline-fixture-token"));
}
Check("valid PNG header", SkinUploadRequest.HasSkinPngHeader(png));
Check("not PNG rejected", !SkinUploadRequest.HasSkinPngHeader(new byte[64]));
Check("empty rejected", !SkinUploadRequest.HasSkinPngHeader(Array.Empty<byte>()));
var wrong = (byte[])png.Clone(); BinaryPrimitives.WriteUInt32BigEndian(wrong.AsSpan(16, 4), 128);
Check("wrong width rejected", !SkinUploadRequest.HasSkinPngHeader(wrong));
Check("oversized body rejected", !SkinUploadRequest.HasSkinPngHeader(new byte[1048577]));
foreach (int status in new[] { 400, 401, 403, 405, 429, 500, 503, 418 }) Check("clear HTTP " + status, SkinUploadRequest.ErrorMessage(status).Contains(status.ToString()));
Console.WriteLine($"{passed}/{passed} interaction/request checks passed. No live accounts or network used.");
