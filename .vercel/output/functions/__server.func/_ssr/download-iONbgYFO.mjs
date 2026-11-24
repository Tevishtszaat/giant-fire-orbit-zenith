import { i as __toESM } from "../_runtime.mjs";
import { G as require_jsx_runtime, K as require_react } from "../_libs/@tanstack/react-router+[...].mjs";
//#region node_modules/.nitro/vite/services/ssr/assets/download-iONbgYFO.js
var import_react = /* @__PURE__ */ __toESM(require_react());
var import_jsx_runtime = require_jsx_runtime();
function DownloadPage() {
	const [message, setMessage] = (0, import_react.useState)("Preparing the installer…");
	(0, import_react.useEffect)(() => {
		let cancel = false;
		(async () => {
			try {
				const res = await fetch("/hullwalker.zip");
				if (!res.ok) throw new Error("missing");
				const packed = new Uint8Array(await res.arrayBuffer());
				const { unzipSync, zipSync, strToU8 } = await import("../_libs/fflate.mjs").then((n) => n.t);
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
	return /* @__PURE__ */ (0, import_jsx_runtime.jsxs)("main", {
		className: "fixed inset-0 flex flex-col items-center justify-center gap-4 bg-bg px-6 text-center",
		children: [
			/* @__PURE__ */ (0, import_jsx_runtime.jsx)("h1", {
				className: "font-display text-3xl tracking-wide text-fg",
				children: "Hullwalker"
			}),
			/* @__PURE__ */ (0, import_jsx_runtime.jsx)("p", {
				className: "max-w-md text-muted",
				children: message
			}),
			/* @__PURE__ */ (0, import_jsx_runtime.jsx)("a", {
				href: "/hullwalker.zip",
				className: "font-mono text-sm text-teal",
				children: "Download the installer"
			})
		]
	});
}
//#endregion
export { DownloadPage as component };
