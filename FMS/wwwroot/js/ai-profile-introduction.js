document.addEventListener("DOMContentLoaded", () => {
    const button = document.getElementById("generate-profile-introduction");
    const description = document.getElementById("Description");
    const status = document.getElementById("ai-introduction-status");

    if (!button || !description || !status) return;

    button.addEventListener("click", async () => {
        const token = document.querySelector('input[name="__RequestVerificationToken"]')?.value;
        if (!token) {
            status.textContent = "Unable to verify this request. Refresh the page and try again.";
            status.classList.add("is-error");
            return;
        }

        button.disabled = true;
        button.innerHTML = '<span aria-hidden="true">&#10022;</span> Generating...';
        status.textContent = "Preparing your profile information and generating an introduction...";
        status.classList.remove("is-error", "is-success");

        try {
            const response = await fetch("/Account/GenerateProfileIntroduction", {
                method: "POST",
                headers: {
                    "RequestVerificationToken": token,
                    "X-Requested-With": "XMLHttpRequest"
                }
            });

            const result = await response.json();
            if (!response.ok) throw new Error(result.message || "Unable to generate your introduction.");

            description.value = result.introduction || "";
            description.dispatchEvent(new Event("input", { bubbles: true }));
            status.textContent = "Your introduction is ready. Review and edit it before saving your professional details.";
            status.classList.add("is-success");
            description.focus();
        } catch (error) {
            status.textContent = error.message || "Something went wrong. Please try again.";
            status.classList.add("is-error");
        } finally {
            button.disabled = false;
            button.innerHTML = '<span aria-hidden="true">&#10022;</span> Generate with AI';
        }
    });
});
