function initReviewDisclosures(scope = document) {
    for (const button of scope.querySelectorAll("[data-review-disclosure]")) {
        if (button.dataset.reviewDisclosureReady === "true") continue;
        const text = document.getElementById(button.getAttribute("aria-controls"));
        if (!text) continue;
        button.dataset.reviewDisclosureReady = "true";
        let expanded = false;

        function updateDisclosure() {
            text.classList.toggle("is-collapsed", !expanded);
            button.hidden = !expanded && text.scrollHeight <= text.clientHeight + 1;
            button.setAttribute("aria-expanded", String(expanded));
            button.textContent = expanded ? "Read less" : "Read more";
        }

        button.addEventListener("click", () => {
            expanded = !expanded;
            updateDisclosure();
            if (!expanded && button.getBoundingClientRect().top < 0) {
                button.scrollIntoView({ block: "center", behavior: "instant" });
            }
        });

        updateDisclosure();
        if (typeof ResizeObserver !== "undefined") {
            const observer = new ResizeObserver(updateDisclosure);
            observer.observe(text);
        }
        document.fonts?.ready?.then(updateDisclosure);
    }
}

initReviewDisclosures();
document.addEventListener("fms:ajax-content-updated", event => {
    if (event.detail?.target) initReviewDisclosures(event.detail.target);
});

for (const results of document.querySelectorAll(".review-results")) {
    const status = results.querySelector("[data-review-status]");
    if (!status) continue;

    function setLoadingStatus() {
        status.textContent = "Loading reviews…";
    }

    results.addEventListener("click", event => {
        const link = event.target.closest("a[data-review-navigation]");
        if (!link || event.defaultPrevented || event.button !== 0 ||
            event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return;

        const destination = new URL(link.href);
        if (destination.pathname === location.pathname && destination.search === location.search) return;
        setLoadingStatus();
    });
    results.querySelector("form[data-review-navigation]").addEventListener("submit", setLoadingStatus);
}

for (const form of document.querySelectorAll("[data-review-form]")) {
    form.addEventListener("submit", () => {
        form.querySelector("[data-review-status]").textContent = "Saving review…";
    });
}

window.addEventListener("pageshow", () => {
    for (const status of document.querySelectorAll("[data-review-status]")) {
        status.textContent = "";
    }
});
