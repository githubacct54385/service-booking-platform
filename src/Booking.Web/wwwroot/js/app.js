// Everything here is an extra: the pages work without it.
if ("serviceWorker" in navigator) {
    navigator.serviceWorker.register("/sw.js");
}

// Name the picked time on the button.
document.addEventListener("change", event => {
    const picked = event.target.dataset.pick;
    const button = event.target.form?.querySelector("[data-label]");
    if (picked && button) {
        button.textContent = button.dataset.label === "Continue"
            ? `Continue · ${picked}`
            : `${button.dataset.label} ${picked}`;
    }
});

// Offer to install: Android and desktop browsers give us a prompt, iPhone only instructions.
const buttons = document.querySelectorAll("[data-install]");
const installed = matchMedia("(display-mode: standalone)").matches || navigator.standalone === true;
const apple = /iPhone|iPad|iPod/.test(navigator.userAgent);
let prompt = null;

const offer = shown => buttons.forEach(button => button.hidden = !shown);

addEventListener("beforeinstallprompt", event => {
    event.preventDefault();
    prompt = event;
    offer(true);
});
addEventListener("appinstalled", () => offer(false));

if (apple && !installed) {
    offer(true);
}

buttons.forEach(button => button.addEventListener("click", async () => {
    if (prompt) {
        await prompt.prompt();
        prompt = null;
        offer(false);
    } else {
        document.getElementById("install-help").showPopover();
    }
}));
