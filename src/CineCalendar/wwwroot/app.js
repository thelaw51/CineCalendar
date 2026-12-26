// iOS keeps a home screen app in memory for days. When it comes back on a later date, start again on today.
document.addEventListener("visibilitychange", () => {
    if (document.visibilityState !== "visible") return;
    const today = new Intl.DateTimeFormat("en-CA", { timeZone: "Europe/London", year: "numeric", month: "2-digit", day: "2-digit" }).format(new Date());
    if (location.pathname === "/" && today !== document.body.dataset.today) location.replace("/");
});
