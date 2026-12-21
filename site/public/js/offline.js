if ("serviceWorker" in navigator) {
	navigator.serviceWorker.register("/sw.js").catch(() => {
		// No worker, no offline copy; the page itself needs neither.
	});
}
