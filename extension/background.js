async function injectOrToggle(tabId) {
  if (!tabId) return;
  try {
    await chrome.scripting.executeScript({
      target: { tabId },
      world: "MAIN",
      func: () => {
        window.__AI_UI_TUNER_AUTO_OPEN__ = true;
      }
    });
    await chrome.scripting.executeScript({
      target: { tabId },
      world: "MAIN",
      files: ["ai-ui-tuner.js"]
    });
  } catch (err) {
    try {
      await chrome.action.setBadgeBackgroundColor({ tabId, color: "#ef4444" });
      await chrome.action.setBadgeText({ tabId, text: "!" });
      setTimeout(() => {
        chrome.action.setBadgeText({ tabId, text: "" }).catch(() => {});
      }, 2000);
    } catch (_) {}
    console.warn("AI UI Tuner cannot inject into this tab:", err?.message || err);
  }
}

chrome.action.onClicked.addListener(async (tab) => {
  if (tab && tab.id) {
    await injectOrToggle(tab.id);
  }
});

chrome.commands.onCommand.addListener(async (command) => {
  if (command !== "toggle-tuner") return;
  const [tab] = await chrome.tabs.query({ active: true, currentWindow: true });
  if (tab && tab.id) {
    await injectOrToggle(tab.id);
  }
});
