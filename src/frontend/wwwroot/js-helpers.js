var App = App || {};
App.getWidth = function (element) {
  return element.getBoundingClientRect().width;
}

App.downloadFileFromStream = async function (fileName, contentStreamReference) {
  const arrayBuffer = await contentStreamReference.arrayBuffer();
  const url = URL.createObjectURL(new Blob([arrayBuffer]));
  const anchor = document.createElement('a');
  anchor.href = url;
  anchor.download = fileName ?? '';
  anchor.click();
  anchor.remove();
  URL.revokeObjectURL(url);
}

// Scrolls a container so that the child sits in the upper third, or to the top without a child
App.scrollToChild = function (container, child) {
  if (!container) {
    return;
  }
  const top = child ? Math.max(child.offsetTop - container.clientHeight / 3, 0) : 0;
  container.scrolledByUser = false;
  container.scrollTo({ top: top, behavior: 'smooth' });
}

// Tells .NET once per gesture (touch or wheel) that the user scrolled the container down. Scrolling by code (App.scrollToChild) doesn't count.
App.onScrolledDown = function (container, dotNet, method) {
  if (!container) {
    return;
  }
  // Measured from where the plan last rested: the browser starts to scroll before it reports the wheel
  let restingAt = container.scrollTop;
  let resting;
  const check = () => {
    if (container.scrolledByUser && container.scrollTop - restingAt > 24) {
      container.scrolledByUser = false;
      // The component may be gone already
      dotNet.invokeMethodAsync(method).catch(() => { });
    }
  };
  const byUser = () => {
    container.scrolledByUser = true;
    check();
  };
  container.addEventListener('touchstart', byUser, { passive: true });
  container.addEventListener('wheel', byUser, { passive: true });
  container.addEventListener('scroll', () => {
    check();
    clearTimeout(resting);
    resting = setTimeout(() => { restingAt = container.scrollTop; }, 150);
  }, { passive: true });
}

const isMac = /Mac|iPhone|iPad/.test(navigator.platform);
document.documentElement.classList.toggle('is-mac', isMac);

// Ctrl+K (Cmd+K on a Mac) opens the menu and puts the cursor into its search. The layout that registered last is the one on the page.
let searchLayout;
App.onSearchShortcut = function (dotNet, method) {
  if (!searchLayout) {
    document.addEventListener('keydown', async e => {
      const pressed = e.key.toLowerCase() === 'k' && (isMac ? e.metaKey && !e.ctrlKey : e.ctrlKey && !e.metaKey) && !e.shiftKey && !e.altKey;
      // Without a club there is no search, and an open dialog keeps the keyboard
      if (!pressed || e.defaultPrevented || !document.querySelector('.nav-search input') || document.querySelector('.mud-dialog')) {
        return;
      }
      e.preventDefault();
      // The layout may be gone already
      await searchLayout.dotNet.invokeMethodAsync(searchLayout.method).catch(() => { });
      const input = document.querySelector('.nav-search input');
      input?.focus({ preventScroll: true });
      input?.select();
    });
  }
  searchLayout = { dotNet, method };
}

// Takes the cursor out of the search of the menu, so it becomes a quiet line again
App.leaveSearch = function () {
  document.activeElement?.closest('.nav-search')?.querySelector('input')?.blur();
}

// Scrolls the nearest scrollable parent (e.g. a dialog) so that the element is visible
App.scrollIntoView = function (element) {
  if (element) {
    element.scrollIntoView({ behavior: 'smooth', block: 'nearest' });
  }
}

// Inserts text at the cursor of the input/textarea inside the container and returns the new value
App.insertAtCursor = function (container, text) {
  const input = container ? container.querySelector('textarea, input') : null;
  if (!input) {
    return null;
  }
  const start = input.selectionStart ?? input.value.length;
  const end = input.selectionEnd ?? input.value.length;
  const value = input.value.slice(0, start) + text + input.value.slice(end);
  input.value = value;
  input.focus();
  input.setSelectionRange(start + text.length, start + text.length);
  return value;
}

// Opens the native share sheet (phones) or copies the url to the clipboard.
// Returns 'shared', 'copied' or 'cancelled'.
App.shareOrCopy = async function (title, text, url) {
  if (navigator.share) {
    try {
      await navigator.share({ title: title, text: text, url: url });
      return 'shared';
    } catch (e) {
      if (e && e.name === 'AbortError') {
        return 'cancelled';
      }
      // Sharing not possible (e.g. not allowed in this context), fall back to the clipboard
    }
  }
  await navigator.clipboard.writeText(url);
  return 'copied';
}

App.copyToClipboard = async function (text) {
  await navigator.clipboard.writeText(text);
}

window.ChangeUrl = function (url) {
  history.pushState(null, '', url);
}


// Goes back in the browser history. Returns false if there is nothing to go back to (e.g. the page was opened in a new tab).
App.goBack = function () {
  if (window.history.length > 1) {
    window.history.back();
    return true;
  }
  return false;
}

// The error bar of index.html is plain HTML, so its text can't come from the app's resources: German for German browsers.
App.localizeErrorBar = function () {
  const bar = document.getElementById('blazor-error-ui');
  if (!bar || !(navigator.language || '').toLowerCase().startsWith('de'))
    return;

  bar.querySelector('.blazor-error-ui__text').textContent = 'Da ist etwas schiefgelaufen. Bitte lade die Seite neu.';
  bar.querySelector('.reload').textContent = 'Neu laden';
  bar.querySelector('.dismiss').setAttribute('aria-label', 'Schließen');
};

App.localizeErrorBar();

// The browser and device, sent along with a message to support
App.getUserAgent = function () {
  return navigator.userAgent;
}

// Drag and drop of the teams page is handled in Blazor. Firefox only starts dragging when the drag carries data, so every element marked
// with data-drag gets an (empty) payload; "copy" shows the plus cursor while Ctrl is held.
document.addEventListener('dragstart', function (e) {
  if (e.target && e.target.closest && e.target.closest('[data-drag]')) {
    e.dataTransfer.setData('text/plain', '');
    e.dataTransfer.effectAllowed = 'copyMove';
  }
});
document.addEventListener('dragover', function (e) {
  if (e.target && e.target.closest && e.target.closest('[data-drop]'))
    e.dataTransfer.dropEffect = e.ctrlKey ? 'copy' : 'move';
});
