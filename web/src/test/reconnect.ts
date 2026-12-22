/** The browser losing its connection and getting it back, after which the page reads what it shows again. */
export function reconnect() {
  window.dispatchEvent(new Event('offline'));
  window.dispatchEvent(new Event('online'));
}
