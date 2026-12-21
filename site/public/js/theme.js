// Runs in <head>, before the first paint, so a kept theme never flashes the default one.
(() => {
	const themes = ["drive-in", "cinematic", "editorial", "classic"];
	const root = document.documentElement;
	let kept = null;
	try {
		kept = localStorage.getItem("nixie-theme");
	} catch {
		// Storage is blocked: the theme lasts for this page only.
	}
	root.dataset.theme = themes.includes(kept) ? kept : "drive-in";
	root.classList.add("js");

	const mark = () => {
		for (const button of document.querySelectorAll("button[data-set-theme]")) {
			button.setAttribute("aria-pressed", String(button.dataset.setTheme === root.dataset.theme));
		}
	};

	document.addEventListener("DOMContentLoaded", mark);
	document.addEventListener("click", (event) => {
		const button = event.target.closest?.("button[data-set-theme]");
		if (!button || !themes.includes(button.dataset.setTheme)) {
			return;
		}
		const apply = () => {
			root.dataset.theme = button.dataset.setTheme;
			mark();
		};
		try {
			localStorage.setItem("nixie-theme", button.dataset.setTheme);
		} catch {
			// As above.
		}
		if (document.startViewTransition && matchMedia("(prefers-reduced-motion: no-preference)").matches) {
			document.startViewTransition(apply);
		} else {
			apply();
		}
	});
	// Another tab changed it.
	addEventListener("storage", (event) => {
		if (event.key === "nixie-theme" && themes.includes(event.newValue)) {
			root.dataset.theme = event.newValue;
			mark();
		}
	});
})();
