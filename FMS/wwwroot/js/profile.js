const photoInput = document.getElementById("ProfilePhoto");
const avatar = document.getElementById("profile-avatar");
const cropper = document.getElementById("profile-photo-cropper");
const cropCanvas = document.getElementById("profile-photo-crop-canvas");
const zoomInput = document.getElementById("profile-photo-zoom");
const cropApply = document.getElementById("profile-photo-crop-apply");
const cropCancel = document.getElementById("profile-photo-crop-cancel");
const cropStatus = document.getElementById("profile-photo-crop-status");

if (photoInput instanceof HTMLInputElement && avatar instanceof HTMLElement
    && cropper instanceof HTMLElement && cropCanvas instanceof HTMLCanvasElement
    && zoomInput instanceof HTMLInputElement && cropApply instanceof HTMLButtonElement
    && cropCancel instanceof HTMLButtonElement && cropStatus instanceof HTMLElement) {
    const form = photoInput.form;
    const context = cropCanvas.getContext("2d");
    const cropSize = cropCanvas.width;
    const maxFileBytes = 5 * 1024 * 1024;
    const acceptedTypes = new Set(["image/jpeg", "image/png", "image/webp"]);
    const originalAvatarNodes = [...avatar.childNodes].map(node => node.cloneNode(true));

    let sourceImage = null;
    let selectedOriginalFile = null;
    let cropHasBeenApplied = false;
    let zoom = 1;
    let offsetX = 0;
    let offsetY = 0;
    let dragging = false;
    let lastPointerX = 0;
    let lastPointerY = 0;
    let croppedPreviewUrl = null;

    const imageWidth = () => sourceImage?.width || sourceImage?.naturalWidth || 0;
    const imageHeight = () => sourceImage?.height || sourceImage?.naturalHeight || 0;
    const baseScale = () => Math.max(cropSize / imageWidth(), cropSize / imageHeight());
    const currentScale = () => baseScale() * zoom;

    function setStatus(message, isError = false) {
        cropStatus.textContent = message;
        cropStatus.classList.toggle("is-error", isError);
    }

    function clampOffsets() {
        const scale = currentScale();
        const width = imageWidth() * scale;
        const height = imageHeight() * scale;
        offsetX = Math.min(0, Math.max(cropSize - width, offsetX));
        offsetY = Math.min(0, Math.max(cropSize - height, offsetY));
    }

    function drawCropPreview() {
        if (!context || !sourceImage) return;
        clampOffsets();
        const scale = currentScale();
        context.clearRect(0, 0, cropSize, cropSize);
        context.fillStyle = "#edf1eb";
        context.fillRect(0, 0, cropSize, cropSize);
        context.imageSmoothingEnabled = true;
        context.imageSmoothingQuality = "high";
        context.drawImage(sourceImage, offsetX, offsetY, imageWidth() * scale, imageHeight() * scale);
    }

    async function decodeImage(file) {
        if (typeof createImageBitmap === "function") {
            try {
                return await createImageBitmap(file, { imageOrientation: "from-image" });
            } catch {
                // Fall through to the Image element path for browsers that reject imageOrientation.
            }
        }
        return await new Promise((resolve, reject) => {
            const image = new Image();
            const url = URL.createObjectURL(file);
            image.onload = () => {
                URL.revokeObjectURL(url);
                resolve(image);
            };
            image.onerror = () => {
                URL.revokeObjectURL(url);
                reject(new Error("The selected image could not be opened."));
            };
            image.src = url;
        });
    }

    function resetCropState() {
        if (sourceImage && typeof sourceImage.close === "function") sourceImage.close();
        sourceImage = null;
        if (croppedPreviewUrl) {
            URL.revokeObjectURL(croppedPreviewUrl);
            croppedPreviewUrl = null;
        }
        selectedOriginalFile = null;
        cropHasBeenApplied = false;
        dragging = false;
        cropper.hidden = true;
        zoomInput.value = "1";
        setStatus("");
        if (context) context.clearRect(0, 0, cropSize, cropSize);
    }

    photoInput.addEventListener("change", async () => {
        const file = photoInput.files?.[0];
        if (!file) return;

        if (!acceptedTypes.has(file.type) || file.size <= 0 || file.size > maxFileBytes) {
            photoInput.value = "";
            resetCropState();
            avatar.replaceChildren(...originalAvatarNodes.map(node => node.cloneNode(true)));
            setStatus("Choose a JPG, PNG or WebP image no larger than 5 MB.", true);
            cropper.hidden = false;
            return;
        }

        try {
            if (sourceImage && typeof sourceImage.close === "function") sourceImage.close();
            sourceImage = await decodeImage(file);
            if (!imageWidth() || !imageHeight()) throw new Error("The selected image has invalid dimensions.");
            if (imageWidth() * imageHeight() > 25000000)
                throw new Error("This image is too large to crop safely. Choose an image under 25 megapixels.");
            selectedOriginalFile = file;
            cropHasBeenApplied = false;
            zoom = 1;
            zoomInput.value = "1";
            const scale = baseScale();
            offsetX = (cropSize - imageWidth() * scale) / 2;
            offsetY = (cropSize - imageHeight() * scale) / 2;
            cropper.hidden = false;
            cropApply.disabled = false;
            drawCropPreview();
            setStatus("Position the image, then choose Use cropped photo.");
        } catch (error) {
            photoInput.value = "";
            resetCropState();
            cropper.hidden = false;
            setStatus(error instanceof Error ? error.message : "The selected image could not be opened.", true);
        }
    });

    zoomInput.addEventListener("input", () => {
        if (!sourceImage) return;
        const oldScale = currentScale();
        const imagePointX = (cropSize / 2 - offsetX) / oldScale;
        const imagePointY = (cropSize / 2 - offsetY) / oldScale;
        zoom = Number(zoomInput.value);
        const newScale = currentScale();
        offsetX = cropSize / 2 - imagePointX * newScale;
        offsetY = cropSize / 2 - imagePointY * newScale;
        drawCropPreview();
    });

    cropCanvas.addEventListener("pointerdown", event => {
        if (!sourceImage) return;
        dragging = true;
        lastPointerX = event.clientX;
        lastPointerY = event.clientY;
        cropCanvas.setPointerCapture(event.pointerId);
    });

    cropCanvas.addEventListener("pointermove", event => {
        if (!dragging || !sourceImage) return;
        const rect = cropCanvas.getBoundingClientRect();
        const scaleX = cropSize / Math.max(1, rect.width);
        const scaleY = cropSize / Math.max(1, rect.height);
        offsetX += (event.clientX - lastPointerX) * scaleX;
        offsetY += (event.clientY - lastPointerY) * scaleY;
        lastPointerX = event.clientX;
        lastPointerY = event.clientY;
        drawCropPreview();
    });

    function stopDragging(event) {
        dragging = false;
        if (event && cropCanvas.hasPointerCapture?.(event.pointerId)) {
            cropCanvas.releasePointerCapture(event.pointerId);
        }
    }
    cropCanvas.addEventListener("pointerup", stopDragging);
    cropCanvas.addEventListener("pointercancel", stopDragging);
    cropCanvas.addEventListener("lostpointercapture", () => { dragging = false; });

    cropApply.addEventListener("click", () => {
        if (!sourceImage || !selectedOriginalFile) return;
        const output = document.createElement("canvas");
        output.width = cropSize;
        output.height = cropSize;
        const outputContext = output.getContext("2d");
        if (!outputContext) {
            setStatus("Your browser could not prepare the cropped image. Please try another browser.", true);
            return;
        }
        const scale = currentScale();
        outputContext.fillStyle = "#ffffff";
        outputContext.fillRect(0, 0, cropSize, cropSize);
        outputContext.imageSmoothingEnabled = true;
        outputContext.imageSmoothingQuality = "high";
        outputContext.drawImage(sourceImage, offsetX, offsetY, imageWidth() * scale, imageHeight() * scale);
        cropApply.disabled = true;
        output.toBlob(blob => {
            if (!blob) {
                cropApply.disabled = false;
                setStatus("The photo could not be cropped. Please try again.", true);
                return;
            }
            const croppedFile = new File([blob], "profile-photo.jpg", {
                type: "image/jpeg",
                lastModified: Date.now()
            });
            const transfer = new DataTransfer();
            transfer.items.add(croppedFile);
            photoInput.files = transfer.files;
            cropHasBeenApplied = true;
            if (croppedPreviewUrl) URL.revokeObjectURL(croppedPreviewUrl);
            croppedPreviewUrl = URL.createObjectURL(blob);
            const preview = document.createElement("img");
            preview.id = "profile-photo-preview";
            preview.alt = "Cropped profile photo preview";
            preview.src = croppedPreviewUrl;
            avatar.replaceChildren(preview);
            cropper.hidden = true;
            setStatus("Photo cropped. Save changes to upload it.");
        }, "image/jpeg", 0.92);
    });

    cropCancel.addEventListener("click", () => {
        photoInput.value = "";
        resetCropState();
        avatar.replaceChildren(...originalAvatarNodes.map(node => node.cloneNode(true)));
    });

    if (form) {
        form.addEventListener("submit", event => {
            if (selectedOriginalFile && !cropHasBeenApplied) {
                event.preventDefault();
                cropper.hidden = false;
                setStatus("Please crop the selected photo or cancel it before saving your profile.", true);
                cropApply.focus();
            }
        });
    }
}
