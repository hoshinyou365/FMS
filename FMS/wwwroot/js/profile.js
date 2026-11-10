const photoInput = document.getElementById("ProfilePhoto");
const avatar = document.getElementById("profile-avatar");

if (photoInput instanceof HTMLInputElement && avatar instanceof HTMLElement) {
    photoInput.addEventListener("change", () => {
        const file = photoInput.files?.[0];
        if (!file || !file.type.startsWith("image/")) {
            return;
        }

        const preview = document.createElement("img");
        preview.id = "profile-photo-preview";
        preview.alt = "Selected profile photo";
        preview.src = URL.createObjectURL(file);
        preview.addEventListener("load", () => {
            const previousPreview = avatar.querySelector("img");
            if (previousPreview) {
                URL.revokeObjectURL(previousPreview.src);
            }

            avatar.replaceChildren(preview);
        }, { once: true });
    });
}
