import { createFileRoute } from '@tanstack/react-router'
function publicOrigin(request: Request) {
  const url = new URL(request.url);
  const forwarded = request.headers.get("x-forwarded-host")?.split(",")[0]?.trim();
  const host = forwarded || request.headers.get("host") || url.host;
  const protoHeader = request.headers.get("x-forwarded-proto")?.split(",")[0]?.trim();
  const proto = protoHeader || (host.startsWith("localhost") || host.startsWith("127.0.0.1") ? "http" : "https");
  return `${proto}://${host}`;
}

export const Route = createFileRoute("/download")({
  server: {
    handlers: {
      GET: async ({ request }) => {
        const origin = publicOrigin(request);
        const packed = await fetch(new URL("/hullwalker.zip", request.url));
        if (!packed.ok) return new Response("Installer is not ready.", { status: 404 });
        const { unzipSync, zipSync, strToU8 } = await import("fflate");
        const files = unzipSync(new Uint8Array(await packed.arrayBuffer()));
        files["Hullwalker/installer/update.url"] = strToU8(`${origin}\n`);
        const out = zipSync(files);
        return new Response(Buffer.from(out), {
          headers: {
            "Content-Type": "application/zip",
            "Content-Disposition": 'attachment; filename="hullwalker.zip"',
            "Cache-Control": "no-store",
          },
        });
      },
    },
  },
});
