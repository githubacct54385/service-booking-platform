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

// The same for a time the owner types.
document.addEventListener("input", event => {
    const form = event.target.form;
    const other = form?.querySelector("[data-pick-typed]");
    const button = form?.querySelector("[data-label]");
    if (!other?.checked || !button || (event.target !== other && event.target.type !== "time")) {
        return;
    }

    const [hour, minute] = form.querySelector("input[type=time]").value.split(":");
    button.textContent = minute
        ? `${button.dataset.label} ${other.dataset.pickTyped} ${hour % 12 || 12}:${minute} ${hour < 12 ? "AM" : "PM"}`
        : "Book";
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

// Copy and share need scripting, so their buttons stay hidden without it.
document.querySelectorAll("[data-copy]").forEach(button => {
    button.hidden = !navigator.clipboard;
    button.addEventListener("click", async () => {
        await navigator.clipboard.writeText(button.dataset.copy);
        button.textContent = "Copied";
    });
});
document.querySelectorAll("[data-share]").forEach(button => {
    button.hidden = !navigator.share;
    button.addEventListener("click", () => navigator.share({ url: button.dataset.share }).catch(() => { }));
});

// Fills the booking address in from the name, until it is typed by hand.
document.querySelectorAll("[data-slug-from]").forEach(slug => {
    const name = document.getElementById(slug.dataset.slugFrom);
    let typed = slug.value !== "";
    slug.addEventListener("input", () => typed = slug.value !== "");
    name.addEventListener("input", () => {
        if (!typed) {
            slug.value = name.value.toLowerCase().replace(/['’]/g, "").replace(/[^a-z0-9]+/g, "-").slice(0, 40).replace(/^-+|-+$/g, "");
        }
    });
});
