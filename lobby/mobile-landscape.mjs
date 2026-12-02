export const mobile = Boolean(navigator.userAgentData?.mobile
  || /Android|iPhone|iPad|iPod|Mobile|Silk/i.test(navigator.userAgent)
  // iPadOS can report a desktop Mac user agent.
  || (navigator.platform === 'MacIntel' && navigator.maxTouchPoints > 1));

const battleHud = mobile ? document.querySelector('.battle-hud') : null;
if (battleHud) {
  function fitBattleHud() {
    const width = window.innerWidth;
    const height = window.innerHeight;
    if (!width || !height) return;
    // Keep enough layout space for the desktop HUD, then fit it to the viewport.
    const scale = Math.min(1, width / 1440, height / 900);
    battleHud.style.width = `${width / scale}px`;
    battleHud.style.height = `${height / scale}px`;
    battleHud.style.transform = `scale(${scale})`;
  }

  fitBattleHud();
  window.addEventListener('resize', fitBattleHud);
}

// The lobby manages orientation for its embedded battle as well.
if (mobile && window.top === window) {
  const portrait = matchMedia('(orientation: portrait)');
  const orientation = screen.orientation;
  const canLock = typeof orientation?.lock === 'function';
  const dialog = document.createElement('dialog');
  dialog.className = 'mobile-landscape';
  dialog.setAttribute('aria-labelledby', 'mobile-landscape-title');
  dialog.setAttribute('aria-describedby', 'mobile-landscape-help');
  dialog.innerHTML = `
    <svg viewBox="0 0 64 52" fill="none" stroke="currentColor" stroke-width="2.5" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">
      <rect x="7" y="22" width="50" height="25" rx="5" />
      <path d="M51 32v5M21 14a13 13 0 0 1 22-4l3 4m0-8v8h-8" />
    </svg>
    <h2 id="mobile-landscape-title">请横屏继续</h2>
    <p id="mobile-landscape-help">将手机或平板横过来，画面会自动恢复。若屏幕没有旋转，请检查系统的屏幕旋转设置。</p>
    <button type="button" hidden>全屏横屏</button>
  `;
  const fullscreen = dialog.querySelector('button');
  fullscreen.hidden = !canLock || !document.fullscreenEnabled;
  document.body.append(dialog);

  function updateOrientation() {
    if (portrait.matches && !dialog.open) dialog.showModal();
    if (!portrait.matches && dialog.open) dialog.close();
  }

  dialog.addEventListener('cancel', event => event.preventDefault());
  portrait.addEventListener('change', updateOrientation);
  fullscreen.addEventListener('click', async () => {
    fullscreen.disabled = true;
    const alreadyFullscreen = document.fullscreenElement;
    try {
      if (!alreadyFullscreen) await document.documentElement.requestFullscreen();
      await orientation.lock('landscape');
    } catch {
      if (!alreadyFullscreen && document.fullscreenElement === document.documentElement) {
        await document.exitFullscreen().catch(() => {});
      }
      fullscreen.hidden = true;
      if (dialog.open) dialog.focus();
    } finally {
      fullscreen.disabled = false;
    }
  });

  updateOrientation();
  // Installed web apps can support locking without entering fullscreen first.
  if (canLock && portrait.matches) orientation.lock('landscape').catch(() => {});
}
