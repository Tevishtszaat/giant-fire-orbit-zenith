import { createFileRoute } from "@tanstack/react-router";
import { useEffect, useState } from "react";

export const Route = createFileRoute("/download")({
  component: DownloadPage,
});

function DownloadPage() {
  const [message, setMessage] = useState("Preparing the installer…");

  useEffect(() => {
    let cancel = false;
    (async () => {
      try {
        const res = await fetch("/hullwalker.zip");
        if (!res.ok) throw new Error("missing");
        const packed = new Uint8Array(await res.arrayBuffer());
        const { unzipSync, zipSync, strToU8 } = await import("fflate");
        const files = unzipSync(packed);
        files["Hullwalker/installer/update.url"] = strToU8(`${window.location.origin}\n`);
        const out = zipSync(files);
        if (cancel) return;
        const blob = new Blob([out], { type: "application/zip" });
        const url = URL.createObjectURL(blob);
        const link = document.createElement("a");
        link.href = url;
        link.download = "hullwalker.zip";
        document.body.appendChild(link);
        link.click();
        link.remove();
        setMessage("Installer downloaded. Run Install.cmd inside the zip.");
      } catch {
        if (cancel) return;
        setMessage("Could not stamp the update address. Downloading the installer as-is.");
        window.location.assign("/hullwalker.zip");
      }
    })();
    return () => {
      cancel = true;
    };
  }, []);

  return (
    <main className="fixed inset-0 flex flex-col items-center justify-center gap-4 bg-bg px-6 text-center">
      <h1 className="font-display text-3xl tracking-wide text-fg">Hullwalker</h1>
      <p className="max-w-md text-muted">{message}</p>
      <a href="/hullwalker.zip" className="font-mono text-sm text-teal">
        Download the installer
      </a>
    </main>
  );
}
