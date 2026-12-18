// Hides a device's desktop-preview image when its request fails. An offline device answers the preview request with
// 404, which would otherwise leave a broken thumbnail on the page. The server's Content-Security-Policy refuses inline
// scripts, so this bundled file stands in for the image's old inline onerror handler.
//
// A resource error event (a failed <img>) does not bubble, so it cannot be caught in the bubbling phase on the window.
// Listening in the capture phase catches it on the way down to the image, for every such image, with one listener.
window.addEventListener("error", (event) => {
  const target = event.target;
  if (target instanceof HTMLImageElement && target.classList.contains("sd-desktop-preview")) {
    // Hidden, not removed: taking it out of the DOM would dangle Blazor's own record of the element.
    target.style.display = "none";
  }
}, true);
