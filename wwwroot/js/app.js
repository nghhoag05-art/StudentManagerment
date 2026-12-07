const sidebar = document.getElementById('appSidebar');
const toggle = document.getElementById('appToggle');
const closeSidebar = document.getElementById('appClose');
const backdrop = document.getElementById('appBackdrop');
const content = document.getElementById('appContent');
const sideCollapse = document.getElementById('sideCollapse');
const mobile = matchMedia('(max-width: 960px)');

if (sideCollapse) {
  const syncCollapseState = () => {
    const collapsed = document.body.classList.contains('is-side-collapsed');
    sideCollapse.setAttribute('aria-pressed', String(collapsed));
    sideCollapse.title = collapsed ? 'Mở rộng thanh điều hướng' : 'Thu gọn thanh điều hướng';
    if (collapsed) {
      document.querySelectorAll('.app-nav__group[data-nav-group]').forEach(g => { g.open = true; });
    }
  };

  sideCollapse.addEventListener('click', () => {
    const collapsed = document.body.classList.toggle('is-side-collapsed');
    try { localStorage.setItem('campus.sidebar.collapsed', collapsed ? '1' : '0'); } catch {}
    syncCollapseState();
  });

  syncCollapseState();
}

// Persist collapsible sidebar group open/closed states
document.querySelectorAll('.app-nav__group[data-nav-group]').forEach(group => {
  const key = `campus.navgroup.${group.dataset.navGroup}`;
  const hasCurrent = group.querySelector('[aria-current="page"]') !== null;
  try {
    const saved = localStorage.getItem(key);
    if (saved === '0' && !hasCurrent && !document.body.classList.contains('is-side-collapsed')) {
      group.open = false;
    }
  } catch {}
  group.addEventListener('toggle', () => {
    if (document.body.classList.contains('is-side-collapsed')) return;
    try { localStorage.setItem(key, group.open ? '1' : '0'); } catch {}
  });
});

if (sidebar && toggle && closeSidebar && backdrop && content) {
  const setSidebar = (open, restoreFocus = true) => {
    sidebar.classList.toggle('is-open', open);
    backdrop.hidden = !open;
    content.inert = open;
    toggle.setAttribute('aria-expanded', String(open));
    if (open) closeSidebar.focus();
    else if (restoreFocus) toggle.focus();
  };

  toggle.addEventListener('click', () => setSidebar(true));
  closeSidebar.addEventListener('click', () => setSidebar(false));
  backdrop.addEventListener('click', () => setSidebar(false));
  mobile.addEventListener('change', event => { if (!event.matches) setSidebar(false, false); });
  document.addEventListener('keydown', event => {
    if (event.key === 'Escape' && sidebar.classList.contains('is-open')) setSidebar(false);
  });
}

const dialog = document.getElementById('confirmDialog');
const message = document.getElementById('confirmMessage');

if (dialog && message) {
  let pending;
  let approvedForm;

  document.addEventListener('submit', event => {
    const form = event.target;
    if (!(form instanceof HTMLFormElement) || !form.dataset.confirm || form === approvedForm) return;
    if (typeof dialog.showModal !== 'function') {
      if (!window.confirm(form.dataset.confirm)) event.preventDefault();
      return;
    }

    event.preventDefault();
    pending = { form, submitter: event.submitter };
    message.textContent = form.dataset.confirm;
    dialog.returnValue = '';
    dialog.showModal();
  });

  dialog.addEventListener('close', () => {
    const submission = pending;
    pending = undefined;
    if (!submission || dialog.returnValue !== 'confirm') return;

    approvedForm = submission.form;
    try {
      submission.form.requestSubmit(submission.submitter ?? undefined);
    } finally {
      approvedForm = undefined;
    }
  });
}

// Live Gmail format validation (Google Gmail rules) on inputs marked [data-gmail-live]
document.querySelectorAll('input[data-gmail-live]').forEach(input => {
  const field = input.closest('.field');
  const feedback = field?.querySelector('[data-gmail-feedback]');
  if (!feedback) return;
  let timer;
  const check = async () => {
    const val = input.value.trim();
    if (!val) {
      feedback.textContent = '';
      feedback.className = 'field-hint';
      return;
    }
    try {
      const res = await fetch(`/api/auth/validate-gmail?gmail=${encodeURIComponent(val)}`);
      if (!res.ok) return;
      const data = await res.json();
      feedback.textContent = data.isValid ? `✓ ${data.message}` : `✕ ${data.message}`;
      feedback.className = data.isValid ? 'field-hint field-hint--ok' : 'field-hint field-hint--err';
    } catch {
      // Ignore transient offline errors
    }
  };
  input.addEventListener('input', () => {
    clearTimeout(timer);
    timer = setTimeout(check, 260);
  });
  input.addEventListener('blur', check);
});

// 24-hour time picker sync (HH:mm)
document.querySelectorAll('[data-time24]').forEach(wrap => {
  const target = wrap.querySelector('[data-time24-target]');
  const hour = wrap.querySelector('[data-time24-hour]');
  const min = wrap.querySelector('[data-time24-min]');
  if (!target || !hour || !min) return;
  const sync = () => { target.value = `${hour.value}:${min.value}`; };
  hour.addEventListener('change', sync);
  min.addEventListener('change', sync);
  sync();
});

// Expandable / Collapsible tables and lists ("Hiện nhiều / Hiện ít")
document.querySelectorAll('[data-expand-list]').forEach(container => {
  const items = Array.from(container.children);
  const initial = Math.max(1, parseInt(container.dataset.expandList || '6', 10));
  const step = Math.max(1, parseInt(container.dataset.expandStep || '10', 10));
  const unit = container.dataset.expandUnit || 'mục';
  const total = items.length;
  if (total <= initial) return;

  let shown = initial;

  const bar = document.createElement('div');
  bar.className = 'expand-bar';

  const meta = document.createElement('span');
  meta.className = 'expand-bar__meta';

  const actions = document.createElement('div');
  actions.className = 'btn-row';

  const moreBtn = document.createElement('button');
  moreBtn.type = 'button';
  moreBtn.className = 'btn btn--secondary btn--sm';

  const allBtn = document.createElement('button');
  allBtn.type = 'button';
  allBtn.className = 'btn btn--secondary btn--sm';

  const lessBtn = document.createElement('button');
  lessBtn.type = 'button';
  lessBtn.className = 'btn btn--secondary btn--sm';

  actions.append(moreBtn, allBtn, lessBtn);
  bar.append(meta, actions);

  const host = container.closest('.table-scroll') || container;
  host.insertAdjacentElement('afterend', bar);

  let headBtn = null;
  const parentCard = container.closest('section.card');
  const cardHead = parentCard?.querySelector(':scope > .card__head');
  if (cardHead && container.dataset.expandHead !== '0') {
    headBtn = document.createElement('button');
    headBtn.type = 'button';
    headBtn.className = 'btn btn--secondary btn--sm expand-head-toggle';
    cardHead.appendChild(headBtn);
  }

  const render = (scrollBack = false) => {
    items.forEach((el, idx) => {
      if (idx < shown) el.removeAttribute('data-expand-hidden');
      else el.setAttribute('data-expand-hidden', '1');
    });

    const remaining = total - shown;
    meta.innerHTML = `Đang hiển thị <strong>${shown}</strong> / ${total} ${unit}`;

    if (remaining > 0) {
      const nextChunk = Math.min(step, remaining);
      moreBtn.hidden = remaining <= step;
      moreBtn.textContent = `Xem thêm +${nextChunk}`;
      allBtn.hidden = false;
      allBtn.textContent = `Hiện tất cả (${total})`;
    } else {
      moreBtn.hidden = true;
      allBtn.hidden = true;
    }

    lessBtn.hidden = shown <= initial;
    lessBtn.textContent = `Hiện ít (${initial})`;

    if (headBtn) {
      const isExpanded = shown > initial;
      headBtn.textContent = isExpanded ? `Thu gọn (${initial} ${unit})` : `Hiện nhiều (${total} ${unit})`;
      headBtn.setAttribute('aria-expanded', String(isExpanded));
    }

    if (scrollBack && parentCard) {
      const rect = parentCard.getBoundingClientRect();
      if (rect.top < 72) {
        parentCard.scrollIntoView({ behavior: 'smooth', block: 'start' });
      }
    }
  };

  moreBtn.addEventListener('click', () => {
    shown = Math.min(total, shown + step);
    render();
  });
  allBtn.addEventListener('click', () => {
    shown = total;
    render();
  });
  lessBtn.addEventListener('click', () => {
    shown = initial;
    render(true);
  });
  headBtn?.addEventListener('click', () => {
    const collapsing = shown > initial;
    shown = collapsing ? initial : total;
    render(collapsing);
  });

  render();
});

// Multi-student bulk picker ("Thêm nhiều học sinh cùng lúc")
document.querySelectorAll('[data-bulk-picker]').forEach(picker => {
  const search = picker.querySelector('[data-bulk-search]');
  const unassignedBtn = picker.querySelector('[data-bulk-unassigned-only]');
  const selectAll = picker.querySelector('[data-bulk-select-all]');
  const clearBtn = picker.querySelector('[data-bulk-clear]');
  const badge = picker.querySelector('[data-bulk-count]');
  const items = Array.from(picker.querySelectorAll('.bulk-picker__item'));
  let onlyUnassigned = false;

  const updateCount = () => {
    const checked = items.filter(el => el.querySelector('input[type="checkbox"]')?.checked).length;
    if (badge) badge.textContent = `Đã chọn: ${checked} SV`;
  };

  const applyFilter = () => {
    const q = (search?.value || '').trim().toLowerCase();
    items.forEach(el => {
      const text = el.dataset.bulkLabel || '';
      const matchesSearch = q.length === 0 || text.includes(q);
      const matchesUnassigned = !onlyUnassigned || el.dataset.unassigned === '1';
      el.hidden = !(matchesSearch && matchesUnassigned);
    });
  };

  search?.addEventListener('input', applyFilter);

  unassignedBtn?.addEventListener('click', () => {
    onlyUnassigned = !onlyUnassigned;
    unassignedBtn.classList.toggle('is-active', onlyUnassigned);
    unassignedBtn.setAttribute('aria-pressed', String(onlyUnassigned));
    applyFilter();
  });

  selectAll?.addEventListener('click', () => {
    items.forEach(el => {
      if (el.hidden) return;
      const cb = el.querySelector('input[type="checkbox"]');
      if (cb) cb.checked = true;
    });
    updateCount();
  });

  clearBtn?.addEventListener('click', () => {
    items.forEach(el => {
      const cb = el.querySelector('input[type="checkbox"]');
      if (cb) cb.checked = false;
    });
    updateCount();
  });

  items.forEach(el => {
    el.querySelector('input[type="checkbox"]')?.addEventListener('change', updateCount);
  });

  updateCount();
});

// Student directory bulk selection toolbar (/Students)
const studentBulkBar = document.querySelector('[data-student-bulk-bar]');
if (studentBulkBar) {
  const countBadge = studentBulkBar.querySelector('[data-student-selected-count]');
  const selectPageBtn = studentBulkBar.querySelector('[data-student-select-page]');
  const clearAllBtn = studentBulkBar.querySelector('[data-student-clear-all]');
  const masterCb = document.querySelector('[data-student-master-cb]');
  const rowCbs = () => Array.from(document.querySelectorAll('[data-student-row-cb]'));

  const syncStudentSelection = () => {
    const all = rowCbs();
    const visible = all.filter(cb => !cb.closest('tr')?.hasAttribute('data-expand-hidden'));
    const checked = all.filter(cb => cb.checked);
    if (countBadge) countBadge.textContent = `Đã chọn: ${checked.length} SV`;
    studentBulkBar.classList.toggle('has-selection', checked.length > 0);
    if (masterCb) {
      masterCb.checked = visible.length > 0 && visible.every(cb => cb.checked);
      masterCb.indeterminate = checked.length > 0 && !masterCb.checked;
    }
  };

  masterCb?.addEventListener('change', () => {
    const target = masterCb.checked;
    rowCbs().forEach(cb => {
      if (!cb.closest('tr')?.hasAttribute('data-expand-hidden')) cb.checked = target;
    });
    syncStudentSelection();
  });

  selectPageBtn?.addEventListener('click', () => {
    rowCbs().forEach(cb => {
      if (!cb.closest('tr')?.hasAttribute('data-expand-hidden')) cb.checked = true;
    });
    syncStudentSelection();
  });

  clearAllBtn?.addEventListener('click', () => {
    rowCbs().forEach(cb => { cb.checked = false; });
    syncStudentSelection();
  });

  document.addEventListener('change', event => {
    if (event.target instanceof HTMLInputElement && event.target.hasAttribute('data-student-row-cb')) {
      syncStudentSelection();
    }
  });

  syncStudentSelection();
}
