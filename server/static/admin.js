(() => {
    const sidebar = document.querySelector("[data-sidebar]");
    const sidebarToggle = document.querySelector("[data-sidebar-toggle]");
    const sidebarCloses = document.querySelectorAll("[data-sidebar-close]");

    if (sidebar && sidebarToggle && sidebarCloses.length) {
        const setSidebarOpen = (open) => {
            document.body.classList.toggle("sidebar-open", open);
            sidebarToggle.setAttribute("aria-expanded", String(open));
            sidebarToggle.setAttribute("aria-label", open ? "关闭导航" : "打开导航");
        };

        sidebarToggle.addEventListener("click", () => {
            setSidebarOpen(sidebarToggle.getAttribute("aria-expanded") !== "true");
        });
        sidebarCloses.forEach((closeButton) => {
            closeButton.addEventListener("click", () => setSidebarOpen(false));
        });
        sidebar.querySelectorAll("a").forEach((link) => {
            link.addEventListener("click", () => setSidebarOpen(false));
        });
        document.addEventListener("keydown", (event) => {
            if (event.key === "Escape" && sidebarToggle.getAttribute("aria-expanded") === "true") {
                setSidebarOpen(false);
                sidebarToggle.focus();
            }
        });
        window.addEventListener("resize", () => {
            if (window.innerWidth > 900) setSidebarOpen(false);
        });
    }

    const dashboard = document.querySelector("[data-dashboard-stats-url]");
    if (dashboard) {
        let refreshing = false;
        let refreshStarted = false;
        let refreshTimer = null;
        const refreshStats = async () => {
            if (document.hidden || refreshing) return;
            refreshing = true;
            try {
                const response = await fetch(dashboard.dataset.dashboardStatsUrl, {
                    cache: "no-store",
                    credentials: "same-origin",
                    headers: { Accept: "application/json" },
                });
                if (!response.ok) return;
                const stats = await response.json();
                document.querySelectorAll("[data-stat]").forEach((element) => {
                    const value = element.dataset.stat
                        .split(".")
                        .reduce((current, key) => current?.[key], stats);
                    if (value !== undefined && value !== null) element.textContent = value;
                });
            } catch (_) {
                // 后台统计失败不应打断正在进行的管理操作。
            } finally {
                refreshing = false;
            }
        };
        const syncStatsRefresh = () => {
            if (refreshTimer !== null) window.clearInterval(refreshTimer);
            refreshTimer = null;
            if (document.hidden) {
                refreshStarted = true;
                return;
            }
            if (refreshStarted) refreshStats();
            refreshStarted = true;
            refreshTimer = window.setInterval(refreshStats, 10_000);
        };
        document.addEventListener("visibilitychange", syncStatsRefresh);
        syncStatsRefresh();
    }

    const syncActionFields = (form) => {
        const type = form.querySelector("[data-action-type]");
        const argumentsWrapper = form.querySelector("[data-action-arguments-wrapper]");
        const target = form.querySelector("[data-action-target]");
        const help = form.querySelector("[data-action-help]");
        if (!type) return;
        const isProgram = type.value === "program";
        if (argumentsWrapper) argumentsWrapper.hidden = !isProgram;
        if (target) {
            target.placeholder = type.value === "url"
                ? "https://example.com"
                : type.value === "uri"
                    ? "例如：classisland://app/settings/general/"
                    : "例如：classisland.exe 或 bin/classisland.exe";
        }
        if (help) {
            help.textContent = type.value === "url"
                ? "网页目标必须使用 HTTPS。"
                : type.value === "uri"
                    ? "系统协议例如 classisland://app/settings/general/；危险协议会被拒绝。"
                    : "程序目标只能是安装目录内的相对 EXE；每行填写一个启动参数。";
        }
    };

    document.querySelectorAll("[data-action-form]").forEach((form) => {
        form.querySelector("[data-action-type]")?.addEventListener("change", () => syncActionFields(form));
        syncActionFields(form);
    });

    document.querySelectorAll("[data-ad-button-form]").forEach((form) => {
        const type = form.querySelector("[data-ad-button-type]");
        const appField = form.querySelector("[data-ad-app-field]");
        const urlField = form.querySelector("[data-ad-url-field]");
        const sync = () => {
            const isApp = type.value === "app";
            const isUrl = type.value === "url";
            appField.hidden = !isApp;
            urlField.hidden = !isUrl;
            appField.querySelector("select").disabled = !isApp;
            appField.querySelector("select").required = isApp;
            urlField.querySelector("input").disabled = !isUrl;
            urlField.querySelector("input").required = isUrl;
        };
        type.addEventListener("change", sync);
        sync();
    });

    const dismissToast = (toast) => {
        if (toast.classList.contains("is-leaving")) return;
        toast.classList.add("is-leaving");
        window.setTimeout(() => toast.remove(), 280);
    };

    const prepareToast = (toast) => {
        if (toast.dataset.toastReady === "true") return;
        toast.dataset.toastReady = "true";
        let remaining = 10_000;
        let startedAt = Date.now();
        let timer = window.setTimeout(() => dismissToast(toast), 10_000);
        const pause = () => {
            if (timer !== null) {
                window.clearTimeout(timer);
                timer = null;
                remaining = Math.max(0, remaining - (Date.now() - startedAt));
            }
            toast.classList.add("is-paused");
        };
        const resume = () => {
            if (timer !== null || toast.classList.contains("is-leaving")) return;
            toast.classList.remove("is-paused");
            startedAt = Date.now();
            timer = window.setTimeout(() => dismissToast(toast), remaining);
        };
        toast.addEventListener("mouseenter", pause);
        toast.addEventListener("mouseleave", resume);
        toast.querySelector("[data-toast-close]")?.addEventListener("click", () => {
            dismissToast(toast);
        });
    };

    const toastRegion = () => {
        let region = document.querySelector(".toast-region");
        if (!region) {
            region = document.createElement("div");
            region.className = "toast-region";
            region.setAttribute("aria-live", "polite");
            region.setAttribute("aria-atomic", "true");
            document.body.append(region);
        }
        return region;
    };

    const showToast = (message, category = "info") => {
        if (!message) return;
        const toast = document.createElement("div");
        const mark = document.createElement("span");
        const text = document.createElement("p");
        const close = document.createElement("button");
        const progress = document.createElement("span");
        const toastCategory = category === "success" || category === "error" ? category : "info";

        toast.className = `toast toast-${toastCategory}`;
        toast.setAttribute("role", toastCategory === "error" ? "alert" : "status");
        mark.className = "toast-mark";
        mark.setAttribute("aria-hidden", "true");
        text.textContent = message;
        close.className = "toast-close";
        close.type = "button";
        close.dataset.toastClose = "true";
        close.setAttribute("aria-label", "关闭提示");
        close.textContent = "×";
        progress.className = "toast-progress";
        progress.setAttribute("aria-hidden", "true");
        toast.append(mark, text, close, progress);
        toastRegion().append(toast);
        prepareToast(toast);
    };

    const sortableRows = (table) => [
        ...table.querySelectorAll("tbody > tr[data-sort-id]"),
    ];

    const refreshTableOrder = (table) => {
        sortableRows(table).forEach((row, index) => {
            const position = row.querySelector("[data-order-position]");
            if (position) position.textContent = String(index + 1).padStart(2, "0");
        });
    };

    const saveTableOrder = async (table) => {
        const data = new FormData();
        data.append("csrf_token", table.dataset.csrfToken);
        table.dataset.sortRevision.split(",").filter(Boolean).forEach((id) => {
            data.append("expected_item_id", id);
        });
        sortableRows(table).forEach((row) => data.append("item_id", row.dataset.sortId));
        const response = await fetch(table.dataset.orderUrl, {
            method: "POST",
            body: data,
            credentials: "same-origin",
            headers: {
                Accept: "application/json",
                "X-Requested-With": "XMLHttpRequest",
            },
        });
        let payload = null;
        try {
            payload = await response.json();
        } catch (_) {
            payload = null;
        }
        if (!response.ok || !payload) {
            throw new Error(payload?.message || "排序保存失败，请刷新后重试");
        }
        table.dataset.sortRevision = sortableRows(table)
            .map((row) => row.dataset.sortId).join(",");
        showToast(payload.message || "顺序已更新", payload.category || "success");
    };

    document.querySelectorAll("[data-sortable-table]").forEach((table) => {
        const body = table.tBodies[0];
        if (!body) return;
        let drag = null;
        let scrollFrame = null;
        const syncRevision = () => {
            table.dataset.sortRevision = sortableRows(table)
                .map((row) => row.dataset.sortId).join(",");
        };
        syncRevision();
        // 表体可能被服务端返回的新行整块替换（恢复默认示例），状态跟着新行重算。
        table.addEventListener("admin:rows-replaced", () => {
            refreshTableOrder(table);
            syncRevision();
        });

        const restore = (ids) => {
            const rows = new Map(sortableRows(table).map((row) => [row.dataset.sortId, row]));
            ids.forEach((id) => {
                const row = rows.get(id);
                if (row) body.insertBefore(row, null);
            });
            refreshTableOrder(table);
        };

        const persist = async (previousOrder) => {
            if (table.dataset.sortSaving === "true") return;
            table.dataset.sortSaving = "true";
            try {
                await saveTableOrder(table);
            } catch (error) {
                restore(previousOrder);
                showToast(error.message || "排序保存失败，请刷新后重试", "error");
            } finally {
                delete table.dataset.sortSaving;
            }
        };

        const moveDraggedRow = (clientX, clientY) => {
            if (!drag) return;
            const target = document.elementFromPoint(clientX, clientY)
                ?.closest("tr[data-sort-id]");
            if (!target || target === drag.row || target.parentElement !== body) return;
            const bounds = target.getBoundingClientRect();
            const reference = clientY < bounds.top + bounds.height / 2
                ? target
                : target.nextElementSibling;
            if (reference === drag.row || reference === drag.row.nextElementSibling) return;
            const positions = window.matchMedia("(prefers-reduced-motion: reduce)").matches
                ? null
                : new Map(sortableRows(table).map((row) => [row, row.offsetTop]));
            body.insertBefore(drag.row, reference);
            positions?.forEach((top, row) => {
                if (row === drag.row || top === row.offsetTop) return;
                row.animate(
                    [{ transform: `translateY(${top - row.offsetTop}px)` }, { transform: "translateY(0)" }],
                    { duration: 180, easing: "cubic-bezier(.2, .8, .2, 1)" },
                );
            });
            drag.changed = true;
            refreshTableOrder(table);
        };

        const autoScroll = () => {
            scrollFrame = null;
            if (!drag) return;
            const edge = Math.min(64, window.innerHeight / 4);
            let delta = 0;
            if (drag.clientY < edge) delta = -Math.ceil((edge - drag.clientY) / 6);
            else if (drag.clientY > window.innerHeight - edge) {
                delta = Math.ceil((drag.clientY - window.innerHeight + edge) / 6);
            }
            if (!delta) return;
            window.scrollBy(0, delta);
            moveDraggedRow(drag.clientX, drag.clientY);
            scrollFrame = window.requestAnimationFrame(autoScroll);
        };

        const finishDrag = (pointerId, save) => {
            if (!drag || drag.pointerId !== pointerId) return;
            const current = drag;
            drag = null;
            if (scrollFrame !== null) {
                window.cancelAnimationFrame(scrollFrame);
                scrollFrame = null;
            }
            current.ghost.remove();
            current.row.classList.remove("is-dragging");
            table.classList.remove("is-sorting");
            if (current.handle.hasPointerCapture?.(pointerId)) {
                current.handle.releasePointerCapture(pointerId);
            }
            if (!save) restore(current.order);
            else if (current.changed) persist(current.order);
        };

        const handlePointerMove = (event) => {
            if (!drag || drag.pointerId !== event.pointerId) return;
            drag.clientX = event.clientX;
            drag.clientY = event.clientY;
            drag.ghost.style.transform = `translate3d(0, ${event.clientY - drag.startY}px, 0)`;
            moveDraggedRow(event.clientX, event.clientY);
            if (scrollFrame === null) {
                scrollFrame = window.requestAnimationFrame(autoScroll);
            }
            event.preventDefault();
        };

        const handlePointerUp = (event) => {
            finishDrag(event.pointerId, true);
        };

        const handlePointerCancel = (event) => {
            finishDrag(event.pointerId, false);
        };

        document.addEventListener("pointermove", handlePointerMove, { passive: false });
        document.addEventListener("pointerup", handlePointerUp);
        document.addEventListener("pointercancel", handlePointerCancel);

        // 事件挂在表体上而不是每个手柄上，表体换成新行后拖拽照样可用。
        body.addEventListener("pointerdown", (event) => {
            const handle = event.target.closest(".drag-handle");
            if (!handle || event.button !== 0 || table.dataset.sortSaving === "true"
                || table.classList.contains("is-filtered")) return;
            const row = handle.closest("tr[data-sort-id]");
            const bounds = row.getBoundingClientRect();
            const ghost = document.createElement("table");
            const ghostRow = row.cloneNode(true);
            ghost.className = "sort-drag-ghost";
            ghost.setAttribute("aria-hidden", "true");
            ghost.style.left = `${bounds.left}px`;
            ghost.style.top = `${bounds.top}px`;
            ghost.style.width = `${bounds.width}px`;
            [...row.cells].forEach((cell, index) => {
                ghostRow.cells[index].style.width = `${cell.getBoundingClientRect().width}px`;
            });
            ghost.append(document.createElement("tbody"));
            ghost.tBodies[0].append(ghostRow);
            document.body.append(ghost);
            drag = {
                pointerId: event.pointerId,
                row,
                handle,
                ghost,
                startY: event.clientY,
                order: sortableRows(table).map((item) => item.dataset.sortId),
                changed: false,
                clientX: event.clientX,
                clientY: event.clientY,
            };
            handle.setPointerCapture(event.pointerId);
            row.classList.add("is-dragging");
            table.classList.add("is-sorting");
            event.preventDefault();
        });

        body.addEventListener("keydown", (event) => {
            const handle = event.target.closest(".drag-handle");
            if (!handle || !["ArrowUp", "ArrowDown"].includes(event.key)
                || table.dataset.sortSaving === "true"
                || table.classList.contains("is-filtered")) return;
            const row = handle.closest("tr[data-sort-id]");
            const sibling = event.key === "ArrowUp"
                ? row.previousElementSibling
                : row.nextElementSibling;
            if (!sibling?.matches("tr[data-sort-id]")) return;
            const previousOrder = sortableRows(table).map((item) => item.dataset.sortId);
            body.insertBefore(row, event.key === "ArrowUp" ? sibling : sibling.nextElementSibling);
            refreshTableOrder(table);
            persist(previousOrder);
            event.preventDefault();
        });
        window.addEventListener("blur", () => {
            if (drag) finishDrag(drag.pointerId, false);
        });
    });

    // 表格搜索按行上 data-search-text 的完整正文即时筛选，单元格显示的是截断后的文字。
    // 有搜索词时只看得到部分行，拖到哪里结果难以预料，所以期间不让排序。
    const filterTable = (table) => {
        const input = document.querySelector(`[data-table-search="${CSS.escape(table.id)}"]`);
        if (!input) return;
        const query = input.value.trim().toLocaleLowerCase();
        const rows = sortableRows(table);
        let shown = 0;
        rows.forEach((row) => {
            const match = !query
                || (row.dataset.searchText || "").toLocaleLowerCase().includes(query);
            row.hidden = !match;
            if (match) shown += 1;
        });
        table.classList.toggle("is-filtered", Boolean(query));
        const hint = input.closest(".table-search")?.querySelector("[data-table-search-hint]");
        if (hint) hint.hidden = !query;
        table.tBodies[0].querySelector("tr[data-search-empty]")?.remove();
        if (query && rows.length && !shown) {
            const row = table.tBodies[0].insertRow();
            const cell = row.insertCell();
            row.dataset.searchEmpty = "true";
            cell.className = "empty";
            cell.colSpan = table.tHead?.rows[0]?.cells.length || 1;
            cell.textContent = table.dataset.searchEmptyMessage || "没有匹配的结果";
        }
        const count = document.querySelector("[data-item-count]");
        if (count) count.textContent = query ? `${shown} / ${rows.length}` : String(rows.length);
    };

    document.querySelectorAll("[data-table-search]").forEach((input) => {
        const table = document.getElementById(input.dataset.tableSearch);
        if (!table) return;
        input.addEventListener("input", () => filterTable(table));
        table.addEventListener("admin:rows-replaced", () => filterTable(table));
        table.addEventListener("admin:rows-removed", () => filterTable(table));
        filterTable(table);
    });

    document.querySelectorAll("[data-toast]").forEach(prepareToast);

    const setButtonLoading = (form, loading, button = form.querySelector("button[type=submit]")) => {
        if (!button) return;
        if (loading) {
            button.dataset.originalLabel = button.textContent.trim();
            button.disabled = true;
            button.setAttribute("aria-busy", "true");
            button.classList.add("is-loading");
            const spinner = document.createElement("span");
            spinner.className = "button-spinner";
            spinner.setAttribute("aria-hidden", "true");
            button.replaceChildren(
                spinner,
                document.createTextNode("处理中…"),
            );
            return;
        }
        button.replaceChildren(document.createTextNode(button.dataset.originalLabel || "提交"));
        delete button.dataset.originalLabel;
        button.disabled = false;
        button.removeAttribute("aria-busy");
        button.classList.remove("is-loading");
    };

    // 每台机器的上限不同（有专属额度的按专属额度），重置后剩余回到各自的上限。
    const updateQuotaLabels = (form) => {
        const section = form.closest(".machine-section");
        if (!section) return;
        const labels = form.dataset.resetKind === "all"
            ? section.querySelectorAll("[data-quota-label]")
            : form.closest("tr")?.querySelectorAll("[data-quota-label]");
        labels?.forEach((label) => {
            const limit = label.dataset.limit;
            label.textContent = `${limit} / ${limit}`;
            const meter = label.previousElementSibling;
            if (meter?.tagName === "METER") meter.value = limit;
        });
    };

    // 服务端在 JSON 里带 fill（{key: 值} 写进 [data-fill=key] 的输入框）或
    // replace（{key: HTML} 换掉 [data-replace=key] 的内容），页面就地更新，不刷新。
    const applyPayload = (payload) => {
        Object.entries(payload.fill || {}).forEach(([key, value]) => {
            document.querySelectorAll(`[data-fill="${CSS.escape(key)}"]`).forEach((field) => {
                field.value = value;
            });
        });
        Object.entries(payload.replace || {}).forEach(([key, html]) => {
            document.querySelectorAll(`[data-replace="${CSS.escape(key)}"]`).forEach((target) => {
                target.innerHTML = html;
                const table = target.closest("[data-sortable-table]");
                if (!table) return;
                const count = document.querySelector("[data-item-count]");
                if (count) count.textContent = String(sortableRows(table).length);
                // 在条数之后发出：有搜索词时由表格搜索改写成「匹配数 / 总数」。
                table.dispatchEvent(new CustomEvent("admin:rows-replaced"));
            });
        });
    };

    // Server Update 先回应、再让 gunicorn 换 worker：等到新 worker 报出新版本才跳转，
    // 否则刷新出来的还是旧 worker 渲染的旧版本。重启期间 Nginx 可能短暂返回 502。
    const waitForVersion = async ({ url, version, commit }) => {
        const deadline = Date.now() + 90000;
        while (Date.now() < deadline) {
            await new Promise((resolve) => setTimeout(resolve, 1500));
            try {
                const response = await fetch(url, {
                    credentials: "same-origin",
                    cache: "no-store",
                    headers: { Accept: "application/json" },
                });
                const running = response.ok ? await response.json() : null;
                if (running?.version === version && running?.commit === commit) return;
            } catch (_) {
                // 旧 worker 已停、新 worker 还没起来，下一轮再问。
            }
        }
        throw new Error("新版本没有按时启动，请到宝塔面板查看 Python 项目日志");
    };

    // 同步预览版和 Server Update 在服务端后台做，进度在服务端记着：点了按钮后看，刷新后接着看。
    // 结束时照回应里带的 replace 更新页面、弹提示，或者跳到 redirect。
    const watchProgress = async (name) => {
        const box = document.querySelector(`[data-progress="${CSS.escape(name)}"]`);
        if (!box || box.dataset.watching === "true") return;
        box.dataset.watching = "true";
        const startButtons = () => document.querySelectorAll(
            `[data-progress-start="${CSS.escape(name)}"]`,
        );
        const draw = ({ title, percent, detail }) => {
            box.querySelector("[data-progress-title]").textContent = title;
            box.querySelector("[data-progress-percent]").textContent = `${percent}%`;
            box.querySelector("[data-progress-detail]").textContent = detail;
            box.querySelector("progress").value = percent;
        };
        if (box.hidden) {
            draw({ title: "正在开始", percent: 0, detail: "" });
            box.hidden = false;
            box.scrollIntoView({ block: "nearest" });
        }
        let payload = null;
        while (!payload) {
            startButtons().forEach((button) => { button.disabled = true; });
            try {
                const response = await fetch(box.dataset.progressUrl, {
                    credentials: "same-origin",
                    cache: "no-store",
                    headers: { Accept: "application/json" },
                });
                // 登录过期了会被带到登录页。
                if (response.redirected) return window.location.reload();
                payload = response.ok ? await response.json() : null;
            } catch (_) {
                // 网络断一下不影响服务端继续做，下一轮再问。
            }
            if (payload?.progress) {
                draw(payload.progress);
                if (payload.awaitVersion) {
                    try {
                        await waitForVersion(payload.awaitVersion);
                    } catch (error) {
                        payload = { message: error.message, category: "error" };
                    }
                    break;
                }
                payload = null;
            }
            if (!payload) await new Promise((resolve) => setTimeout(resolve, 1000));
        }
        if (payload.redirect) return window.location.assign(payload.redirect);
        applyPayload(payload);
        if (payload.message) showToast(payload.message, payload.category);
        box.hidden = true;
        delete box.dataset.watching;
        startButtons().forEach((button) => { button.disabled = false; });
    };
    document.querySelectorAll("[data-progress]:not([hidden])").forEach((box) => {
        watchProgress(box.dataset.progress);
    });

    // 有多个提交按钮的表单（如专属额度的「保存」和「恢复默认」）要带上按下的那个。
    const submitAsync = async (form, submitter = null) => {
        if (form.dataset.submitting === "true") return false;
        form.dataset.submitting = "true";
        // 先取表单数据再进入加载态：禁用后的按钮不会被 FormData 收进去。
        const body = new FormData(form, submitter);
        const button = submitter || form.querySelector("button[type=submit]");
        setButtonLoading(form, true, button);
        let navigating = false;
        let succeeded = false;
        let watch = null;
        try {
            const response = await fetch(form.action, {
                method: (form.method || "POST").toUpperCase(),
                body,
                credentials: "same-origin",
                headers: {
                    Accept: "application/json",
                    "X-Requested-With": "XMLHttpRequest",
                },
            });
            let payload = null;
            try {
                payload = await response.json();
            } catch (_) {
                payload = null;
            }
            if (!response.ok || !payload) {
                throw new Error(payload?.message || "操作失败，请稍后重试");
            }
            if (payload.redirect) {
                // 提示由服务端闪存到目标页显示；按钮保持加载状态直到离开本页。
                navigating = true;
                window.location.assign(payload.redirect);
                return;
            }
            if (form.dataset.resetKind) updateQuotaLabels(form);
            applyPayload(payload);
            succeeded = true;
            if (payload.watch) {
                watch = payload.watch;
                return succeeded;
            }
            showToast(payload?.message || "操作已完成", payload?.category || "success");
            if (form.dataset.removeOnSuccess) {
                const target = form.closest(form.dataset.removeOnSuccess);
                const table = target?.closest("table");
                target?.remove();
                refreshTableOrder(table);
                if (table?.matches("[data-sortable-table]")) {
                    table.dataset.sortRevision = sortableRows(table)
                        .map((row) => row.dataset.sortId).join(",");
                }
                if (table?.dataset.emptyMessage && !table.tBodies[0]?.rows.length) {
                    const row = table.tBodies[0].insertRow();
                    const cell = row.insertCell();
                    cell.className = "empty";
                    cell.colSpan = table.tHead?.rows[0]?.cells.length || 1;
                    cell.textContent = table.dataset.emptyMessage;
                }
                const count = document.querySelector("[data-item-count]");
                if (target && count) {
                    count.textContent = String(Math.max(0, Number(count.textContent) - 1));
                }
                if (target) table?.dispatchEvent(new CustomEvent("admin:rows-removed"));
            }
        } catch (error) {
            showToast(error.message || "操作失败，请稍后重试", "error");
        } finally {
            if (!navigating) {
                delete form.dataset.submitting;
                setButtonLoading(form, false, button);
            }
            // 等按钮换回原来的字再开始看，进行中由 watchProgress 停用它。
            if (watch) watchProgress(watch);
        }
        return succeeded;
    };

    let activeConfirm = null;
    const showConfirm = (form, submitter = null) => {
        if (activeConfirm) return;
        const previousFocus = document.activeElement;
        const backdrop = document.createElement("div");
        const dialog = document.createElement("section");
        const title = document.createElement("h2");
        const message = document.createElement("p");
        const actions = document.createElement("div");
        const cancelButton = document.createElement("button");
        const confirmButton = document.createElement("button");

        backdrop.className = "confirm-backdrop";
        dialog.className = "confirm-dialog";
        dialog.setAttribute("role", "dialog");
        dialog.setAttribute("aria-modal", "true");
        dialog.setAttribute("aria-labelledby", "confirm-title");
        title.id = "confirm-title";
        title.textContent = "确认操作";
        message.textContent = form.dataset.confirm;
        actions.className = "confirm-actions";
        cancelButton.className = "button button-secondary";
        cancelButton.type = "button";
        cancelButton.textContent = "取消";
        confirmButton.className = "button button-danger";
        confirmButton.type = "button";
        confirmButton.textContent = submitter?.textContent?.trim() || "确认";
        actions.append(cancelButton, confirmButton);
        dialog.append(title, message, actions);
        // 表单里的 [data-confirm-options]（如一键去噪的思考开关）搬进确认框显示，关框时搬回
        // 表单原处，勾选的值才会随表单提交，下次打开也还是上次的选择。
        const options = form.querySelector("[data-confirm-options]");
        const optionsHome = options && document.createComment("confirm-options");
        if (options) {
            options.replaceWith(optionsHome);
            dialog.insertBefore(options, actions);
            options.hidden = false;
        }
        backdrop.append(dialog);
        document.body.append(backdrop);
        activeConfirm = backdrop;

        const close = () => {
            if (options) {
                options.hidden = true;
                optionsHome.replaceWith(options);
            }
            backdrop.remove();
            activeConfirm = null;
            previousFocus?.focus();
            document.removeEventListener("keydown", onKeyDown);
        };
        const onKeyDown = (event) => {
            if (event.key === "Escape") close();
        };
        cancelButton.addEventListener("click", close);
        confirmButton.addEventListener("click", () => {
            form.dataset.confirmed = "true";
            close();
            form.requestSubmit(submitter || undefined);
        });
        backdrop.addEventListener("click", (event) => {
            if (event.target === backdrop) close();
        });
        document.addEventListener("keydown", onKeyDown);
        cancelButton.focus();
    };

    // 专属额度弹窗只有一个，打开时填入被点那一行的机器。保存后服务端换掉那一行，
    // 原来的按钮随之销毁，所以焦点交还给新行里的同一个按钮。
    const quotaDialog = document.querySelector("[data-quota-dialog]");
    if (quotaDialog) {
        const form = quotaDialog.querySelector("form");
        const input = form.elements.daily_limit;
        const restoreButton = form.querySelector("[data-quota-restore]");
        let machineCode = "";
        const editButton = () => document.querySelector(
            `[data-replace="machine-${CSS.escape(machineCode)}"] [data-quota-edit]`,
        );
        const close = () => {
            if (quotaDialog.hidden) return;
            quotaDialog.hidden = true;
            editButton()?.focus();
        };
        document.addEventListener("click", (event) => {
            const button = event.target.closest("[data-quota-edit]");
            if (!button) return;
            machineCode = button.dataset.machineCode;
            form.action = button.dataset.quotaAction;
            quotaDialog.querySelector("[data-quota-machine]").textContent = machineCode;
            input.value = button.dataset.quotaOverride;
            restoreButton.hidden = button.dataset.quotaOverride === "";
            quotaDialog.hidden = false;
            input.focus();
            input.select();
        });
        quotaDialog.querySelector("[data-quota-cancel]").addEventListener("click", close);
        quotaDialog.addEventListener("click", (event) => {
            if (event.target === quotaDialog) close();
        });
        document.addEventListener("keydown", (event) => {
            if (event.key === "Escape") close();
        });
        form.addEventListener("submit", async (event) => {
            event.preventDefault();
            if (await submitAsync(form, event.submitter)) close();
        });
    }

    // 委托到 document：服务端换进来的新行里的表单同样生效。
    document.addEventListener("click", (event) => {
        const button = event.target.closest("button[data-confirm]");
        if (!button?.form) return;
        event.preventDefault();
        showConfirm(button.form, button);
    });

    document.addEventListener("submit", (event) => {
        const form = event.target;
        if (form.dataset.confirm && form.dataset.confirmed !== "true") {
            event.preventDefault();
            showConfirm(form);
            return;
        }
        if (!form.matches("[data-async-form]")) return;
        delete form.dataset.confirmed;
        event.preventDefault();
        submitAsync(form);
    });
    // —— Prompt Example 编辑区：Image Marker 检查、图片和输出预览 ——
    // 规则与客户端 app/common/ai_markdown.py 一致：四种括号是同一种标记的不同写法，
    // 投送时被加粗的标记照样换回图片，只有输入里没有的编号会原样显示成文字。
    const MARKER_SOURCE = "【图(\\d{1,3})】|〔图(\\d{1,3})〕|〖图(\\d{1,3})〗|【图片(\\d{1,3})】";
    const EMPHASIS_SOURCE = "(\\*\\*\\*|___|\\*\\*|__|~~|\\*|_)";
    const escapeRegExp = (text) => text.replace(/[.*+?^${}()|[\]\\]/g, "\\$&");
    const escapeHtml = (text) => text
        .replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;").replace(/"/g, "&quot;");

    const findMarkers = (text) => [...text.matchAll(new RegExp(MARKER_SOURCE, "g"))].map((match) => ({
        label: match[0],
        index: match.index,
        number: Number(match.slice(1).find(Boolean)),
    }));

    const templateRegExp = (template, flags = "g") => new RegExp(
        escapeRegExp(template).replace("\\{\\}", "(\\d{1,3})"), flags,
    );

    const analyseMarkers = (input, output) => {
        const inputLabels = [...new Set(findMarkers(input).map((marker) => marker.label))];
        const known = new Set(inputLabels);
        const placed = new Set();
        const occurrences = findMarkers(output).map((marker) => {
            const before = output.slice(0, marker.index).match(new RegExp(`${EMPHASIS_SOURCE}$`));
            const after = output.slice(marker.index + marker.label.length);
            const bolded = Boolean(before && after.startsWith(before[1]));
            const extra = !known.has(marker.label) || placed.has(marker.label);
            if (!extra) placed.add(marker.label);
            return { ...marker, bolded, extra, outOfOrder: false };
        });
        let furthest = -1;
        occurrences.filter((marker) => !marker.extra).forEach((marker) => {
            const position = inputLabels.indexOf(marker.label);
            if (position < furthest) marker.outOfOrder = true;
            furthest = Math.max(furthest, position);
        });
        return {
            inputLabels,
            missing: new Set(inputLabels.filter((label) => !placed.has(label))),
            occurrences,
        };
    };

    const fixMarkers = (input, output) => {
        let text = output.replace(
            new RegExp(`${EMPHASIS_SOURCE}(${MARKER_SOURCE})\\1`, "g"),
            (_, __, label) => label,
        );
        const extras = analyseMarkers(input, text).occurrences.filter((marker) => marker.extra);
        extras.reverse().forEach((marker) => {
            const lineStart = text.lastIndexOf("\n", marker.index - 1) + 1;
            const lineEndIndex = text.indexOf("\n", marker.index);
            const lineEnd = lineEndIndex === -1 ? text.length : lineEndIndex;
            const line = text.slice(lineStart, marker.index) + text.slice(marker.index + marker.label.length, lineEnd);
            if (line.trim()) {
                text = text.slice(0, marker.index) + text.slice(marker.index + marker.label.length);
            } else {
                // 标记独占一行：连同这一行一起删，不留空行。
                text = text.slice(0, lineStart) + text.slice(Math.min(text.length, lineEnd + 1));
            }
        });
        return text;
    };

    const renderInline = (text, imageFor) => {
        const tokens = [];
        const keep = (html) => {
            tokens.push(html);
            return `\u0000${tokens.length - 1}\u0000`;
        };
        let html = text
            .replace(/!\[[^\]\n]*\]\([^)\n]*\)/g, () => keep('<span class="preview-image-missing">图片</span>'))
            .replace(new RegExp(MARKER_SOURCE, "g"), (label) => keep(imageFor(label)))
            .replace(/`([^`\n]+)`/g, (_, code) => keep(`<code>${escapeHtml(code)}</code>`));
        html = escapeHtml(html)
            .replace(/\[([^\]\n]+)\]\([^)\n]*\)/g, "$1")
            .replace(/(\*\*|__)(?=\S)(.+?)(?<=\S)\1/g, "<strong>$2</strong>")
            .replace(/~~(?=\S)(.+?)(?<=\S)~~/g, "<del>$1</del>")
            .replace(/(^|[^\w*])\*(?=\S)([^*\n]+?)(?<=\S)\*(?!\w)/g, "$1<em>$2</em>")
            .replace(/(^|[^\w_])_(?=\S)([^_\n]+?)(?<=\S)_(?!\w)/g, "$1<em>$2</em>");
        return html.replace(/\u0000(\d+)\u0000/g, (_, index) => tokens[Number(index)]);
    };

    // 行首空白按列算，Tab 跳到下一个 4 的倍数，与 CommonMark 相同。
    const columnsOf = (whitespace) => [...whitespace].reduce(
        (column, char) => (char === "\t" ? column + 4 - (column % 4) : column + 1), 0,
    );
    const HORIZONTAL_RULE = /^\s*([-*_])(\s*\1){2,}\s*$/;

    const listItemOf = (line) => {
        const match = line.match(/^([ \t]*)([-*+]|\d{1,9}[.)])([ \t]+)(.*)$/);
        if (!match) return null;
        const indent = columnsOf(match[1]);
        let gap = columnsOf(match[1] + match[2] + match[3]) - indent - match[2].length;
        // 标记后空了 5 列以上时，正文从标记后第 1 列算起（多出的算缩进代码，这里照正文显示）。
        if (gap > 4 || !match[4].trim()) gap = 1;
        const ordered = /\d/.test(match[2]);
        return {
            type: ordered ? "ol" : "ul",
            start: ordered ? Number.parseInt(match[2], 10) : 1,
            indent,
            contentColumn: indent + match[2].length + gap,
            text: match[4].trim(),
        };
    };

    // 投送的方言（docs/adr/0015）：单个换行就换行；只隔空行的引用并入上一个引用或 Alert，
    // 遇到下一个 [!KIND] 才另起一块。列表照 CommonMark 嵌套：子项要缩进到上一项正文的起始列
    // （「- 」后 2 列、「1. 」后 3 列），与投送的 markdown-it 一致。
    const renderMarkdown = (text, imageFor) => {
        const lines = text.replace(/\r\n?/g, "\n").split("\n");
        const blocks = [];
        let current = null;
        // 打开着的各层列表，最外层在前；每层的最后一项是正在写的那项。
        let lists = null;
        let listBlank = false;
        const close = () => {
            current = null;
        };
        const lineHtml = (line) => renderInline(line, imageFor);
        const newList = (item) => ({ type: item.type, start: item.start, items: [] });
        const addItem = (list, item) => {
            list.items.push({
                contentColumn: item.contentColumn,
                parts: [{ type: "text", lines: [item.text] }],
            });
        };
        const openItem = (depth) => lists[depth].items.at(-1);
        const continueList = (line) => {
            if (HORIZONTAL_RULE.test(line)) return false;
            const item = listItemOf(line);
            if (item) {
                while (lists.length > 1 && item.indent < openItem(lists.length - 2).contentColumn) {
                    lists.pop();
                }
                const depth = lists.length - 1;
                if (item.indent >= openItem(depth).contentColumn) {
                    const child = newList(item);
                    openItem(depth).parts.push(child);
                    lists.push(child);
                } else if (lists[depth].type !== item.type) {
                    const sibling = newList(item);
                    if (depth === 0) blocks.push({ type: "list", list: sibling });
                    else openItem(depth - 1).parts.push(sibling);
                    lists[depth] = sibling;
                }
                addItem(lists.at(-1), item);
                listBlank = false;
                return true;
            }
            const indent = columnsOf(line.match(/^[ \t]*/)[0]);
            if (listBlank) {
                // 空行之后只有缩进到某项正文起始列的文字还属于那一项。
                for (let depth = lists.length - 1; depth >= 0; depth -= 1) {
                    if (indent >= openItem(depth).contentColumn) {
                        lists.length = depth + 1;
                        openItem(depth).parts.push({ type: "text", lines: [line.trim()] });
                        listBlank = false;
                        return true;
                    }
                }
                return false;
            }
            if (/^\s*(#{1,6}\s|>)/.test(line)) return false;
            // 紧跟着的文字接在最里层那项后面（CommonMark 的惰性续行），投送里单个换行就换行。
            const parts = openItem(lists.length - 1).parts;
            if (parts.at(-1).type === "text") parts.at(-1).lines.push(line.trim());
            else parts.push({ type: "text", lines: [line.trim()] });
            return true;
        };
        lines.forEach((line) => {
            const quote = line.match(/^\s*>\s?(.*)$/);
            if (!line.trim()) {
                if (lists) listBlank = true;
                else if (current?.type !== "quote") close();
                else current.blank = true;
                return;
            }
            if (lists) {
                if (continueList(line)) return;
                lists = null;
                listBlank = false;
            }
            if (quote) {
                const alert = quote[1].match(/^\s*\[!(NOTE|TIP|IMPORTANT|WARNING|CAUTION)\]\s*(.*)$/i);
                if (alert || current?.type !== "quote") {
                    current = { type: "quote", kind: alert ? alert[1].toLowerCase() : "quote", lines: [] };
                    blocks.push(current);
                    if (alert && alert[2]) current.lines.push(alert[2]);
                } else if (current.blank) {
                    current.lines.push("");
                }
                current.blank = false;
                if (!alert) current.lines.push(quote[1]);
                return;
            }
            if (current?.type === "quote") close();
            if (HORIZONTAL_RULE.test(line)) {
                blocks.push({ type: "hr" });
                close();
                return;
            }
            const heading = line.match(/^\s*(#{1,6})\s+(.*)$/);
            if (heading) {
                blocks.push({ type: "heading", level: heading[1].length, text: heading[2] });
                close();
                return;
            }
            const item = listItemOf(line);
            if (item) {
                const list = newList(item);
                addItem(list, item);
                blocks.push({ type: "list", list });
                lists = [list];
                close();
                return;
            }
            if (current?.type !== "paragraph") {
                current = { type: "paragraph", lines: [] };
                blocks.push(current);
            }
            current.lines.push(line);
        });
        const listHtml = (list) => {
            const start = list.type === "ol" && list.start !== 1 ? ` start="${list.start}"` : "";
            const items = list.items.map((item) => `<li>${item.parts.map((part, index) => {
                if (part.type !== "text") return listHtml(part);
                const body = part.lines.map(lineHtml).join("<br>");
                return index === 0 ? body : `<p>${body}</p>`;
            }).join("")}</li>`);
            return `<${list.type}${start}>${items.join("")}</${list.type}>`;
        };
        return blocks.map((block) => {
            if (block.type === "hr") return "<hr>";
            if (block.type === "heading") return `<h${block.level}>${lineHtml(block.text)}</h${block.level}>`;
            if (block.type === "list") return listHtml(block.list);
            if (block.type === "quote") {
                const body = block.lines.map(lineHtml).join("<br>");
                if (block.kind === "quote") return `<blockquote>${body}</blockquote>`;
                const title = block.kind[0].toUpperCase() + block.kind.slice(1);
                // 后台的 CSP 不允许 style 属性，颜色按种类挂在类名上。
                return `<blockquote class="preview-alert preview-alert-${block.kind}"><p class="preview-alert-title">${title}</p>${body}</blockquote>`;
            }
            return `<p>${block.lines.map(lineHtml).join("<br>")}</p>`;
        }).join("");
    };

    // 上传的图片在浏览器里缩到长边 2400 px、压成 1.5 MB 以内的 JPEG，与老师电脑发来的一致。
    const MAX_IMAGE_SIDE = 2400;
    const MAX_IMAGE_BYTES = 1_500_000;
    const compressImage = async (file) => {
        const bitmap = await createImageBitmap(file);
        const scale = Math.min(1, MAX_IMAGE_SIDE / Math.max(bitmap.width, bitmap.height));
        const canvas = document.createElement("canvas");
        canvas.width = Math.max(1, Math.round(bitmap.width * scale));
        canvas.height = Math.max(1, Math.round(bitmap.height * scale));
        const context = canvas.getContext("2d");
        context.fillStyle = "#ffffff";
        context.fillRect(0, 0, canvas.width, canvas.height);
        context.drawImage(bitmap, 0, 0, canvas.width, canvas.height);
        bitmap.close?.();
        for (const quality of [0.85, 0.75, 0.65, 0.55, 0.45]) {
            const blob = await new Promise((resolve) => canvas.toBlob(resolve, "image/jpeg", quality));
            if (blob && blob.size <= MAX_IMAGE_BYTES) {
                return await new Promise((resolve, reject) => {
                    const reader = new FileReader();
                    reader.onload = () => resolve(reader.result);
                    reader.onerror = () => reject(reader.error);
                    reader.readAsDataURL(blob);
                });
            }
        }
        throw new Error("图片压缩后仍超过 1.5 MB，请换一张小一点的图");
    };

    document.querySelectorAll("[data-example-editor]").forEach((editor) => {
        const input = editor.querySelector("[data-editor-input]");
        const output = editor.querySelector("[data-editor-output]");
        const chips = {
            input: editor.querySelector('[data-marker-chips="input"]'),
            output: editor.querySelector('[data-marker-chips="output"]'),
        };
        const warning = editor.querySelector("[data-marker-warning]");
        const warningText = editor.querySelector("[data-marker-warning-text]");
        const fixButton = editor.querySelector("[data-marker-fix]");
        const strip = editor.querySelector("[data-image-strip]");
        const emptyStrip = editor.querySelector("[data-image-empty]");
        const upload = editor.querySelector("[data-image-upload]");
        const hiddenInputs = editor.querySelector("[data-image-inputs]");
        const preview = editor.querySelector("[data-markdown-preview]");
        const template = editor.dataset.markerTemplate || "【图{}】";
        const formId = input.getAttribute("form");
        let images = JSON.parse(editor.dataset.images || "[]");

        // 只有和图片同一种括号的标记才对应图片：另一种括号是老师自己写的字。
        const imageForLabel = (label) => {
            const match = label.match(templateRegExp(template, ""));
            if (!match || match[0] !== label) return undefined;
            return images.find((image) => image.n === Number(match[1]))?.url;
        };
        const imageFor = (label) => {
            const url = imageForLabel(label);
            return url
                ? `<img class="preview-image" src="${escapeHtml(url)}" alt="${escapeHtml(label)}">`
                : `<span class="preview-image-missing">${escapeHtml(label)}</span>`;
        };

        const chip = (label, notes, danger) => {
            const element = document.createElement("span");
            element.className = `marker-chip${danger ? " is-danger" : notes.length ? " is-muted" : ""}`;
            const url = imageForLabel(label);
            if (url) {
                const thumbnail = document.createElement("img");
                thumbnail.src = url;
                thumbnail.alt = "";
                element.append(thumbnail);
            }
            element.append(document.createTextNode(label.replace(/[【】〔〕〖〗]/g, "")));
            if (notes.length) {
                const note = document.createElement("small");
                note.textContent = notes.join("、");
                element.append(note);
            }
            return element;
        };

        const refresh = () => {
            const result = analyseMarkers(input.value, output.value);
            chips.input.replaceChildren(...result.inputLabels.map((label) => chip(
                label, result.missing.has(label) ? ["输出里没放"] : [], false,
            )));
            chips.output.replaceChildren(...result.occurrences.map((marker) => chip(
                marker.label,
                marker.extra
                    ? ["多余"]
                    : [marker.bolded && "加粗", marker.outOfOrder && "顺序不同"].filter(Boolean),
                marker.extra,
            )));
            const extras = result.occurrences.filter((marker) => marker.extra).length;
            const bolded = result.occurrences.filter((marker) => marker.bolded && !marker.extra).length;
            warning.hidden = !extras && !bolded;
            warning.classList.toggle("is-danger", extras > 0);
            warningText.textContent = extras
                ? `输出里有 ${extras} 个输入里没有或重复的图片标记，投送时会原样显示成文字。`
                : `输出里有 ${bolded} 个图片标记被加粗了，示例会教 AI 也这样写。`;
            preview.innerHTML = renderMarkdown(output.value, imageFor);
        };

        const syncImages = () => {
            images.sort((a, b) => a.n - b.n);
            hiddenInputs.replaceChildren(...images.map((image) => {
                const field = document.createElement("input");
                field.type = "hidden";
                field.name = "image";
                field.value = image.value;
                if (formId) field.setAttribute("form", formId);
                return field;
            }));
            strip.querySelectorAll(".image-card").forEach((card) => card.remove());
            emptyStrip.hidden = images.length > 0;
            images.forEach((image) => {
                const card = document.createElement("figure");
                const picture = document.createElement("img");
                const caption = document.createElement("figcaption");
                const remove = document.createElement("button");
                card.className = "image-card";
                picture.src = image.url;
                picture.alt = template.replace("{}", image.n);
                caption.textContent = template.replace("{}", image.n);
                remove.type = "button";
                remove.className = "table-action";
                remove.textContent = "删除";
                remove.addEventListener("click", () => removeImage(image.n));
                caption.append(remove);
                // 示例发给模型时只带这段描述；留空的由服务端保存时让整理模型写。
                const description = document.createElement("textarea");
                description.name = `image_text_${image.n}`;
                description.rows = 5;
                description.value = image.text || "";
                description.placeholder = "文字描述：留空时保存会让整理模型看图写好";
                description.setAttribute("aria-label", `${template.replace("{}", image.n)} 的文字描述`);
                if (formId) description.setAttribute("form", formId);
                description.addEventListener("input", () => { image.text = description.value; });
                card.append(picture, caption, description);
                strip.append(card);
            });
            refresh();
        };

        const renumber = (text, removed) => {
            const label = escapeRegExp(template.replace("{}", removed));
            // 独占一行的标记连同这一行一起删，不留空行。
            const cleared = text
                .replace(new RegExp(`^[ \\t]*${label}[ \\t]*(?:\\n|$)`, "gm"), "")
                .replace(new RegExp(label, "g"), "");
            return cleared.replace(templateRegExp(template), (marker, number) => {
                const value = Number(number);
                return value > removed ? template.replace("{}", value - 1) : marker;
            });
        };

        const removeImage = (number) => {
            images = images.filter((image) => image.n !== number).map((image) => {
                if (image.n < number) return image;
                const n = image.n - 1;
                return { ...image, n, value: `${n}|${image.value.split("|").slice(1).join("|")}` };
            });
            input.value = renumber(input.value, number);
            output.value = renumber(output.value, number);
            syncImages();
            showToast("已删除这张图和它的标记，后面的图片编号依次减一", "info");
        };

        const nextNumber = () => Math.max(
            0,
            ...images.map((image) => image.n),
            ...[...input.value.matchAll(templateRegExp(template)), ...output.value.matchAll(templateRegExp(template))]
                .map((match) => Number(match[1])),
        ) + 1;

        const insertMarker = (label) => {
            const start = input.selectionStart ?? input.value.length;
            const end = input.selectionEnd ?? start;
            const before = input.value.slice(0, start);
            const after = input.value.slice(end);
            const prefix = before && !before.endsWith("\n") ? "\n" : "";
            const suffix = after && !after.startsWith("\n") ? "\n" : "";
            input.value = `${before}${prefix}${label}${suffix}${after}`;
            const caret = before.length + prefix.length + label.length;
            input.setSelectionRange(caret, caret);
        };

        upload.addEventListener("change", async () => {
            const files = [...upload.files];
            upload.value = "";
            for (const file of files) {
                try {
                    const dataUrl = await compressImage(file);
                    const n = nextNumber();
                    images.push({ n, value: `${n}|${dataUrl}`, url: dataUrl });
                    insertMarker(template.replace("{}", n));
                } catch (error) {
                    showToast(error.message || `无法读取图片 ${file.name}`, "error");
                }
            }
            syncImages();
        });

        fixButton.addEventListener("click", () => {
            output.value = fixMarkers(input.value, output.value);
            refresh();
        });
        input.addEventListener("input", refresh);
        output.addEventListener("input", refresh);
        syncImages();
    });
})();
