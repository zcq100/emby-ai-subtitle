define(['baseView', 'loading', 'emby-input', 'emby-button', 'emby-toggle', 'emby-select', 'emby-textarea', 'emby-scroller'], function (BaseView, loading) {
    'use strict';

    var pluginUniqueId = 'b3a6e2c1-7d4f-4a8b-9c5e-1f2a3b4c5d6e';
    var JOB_PAGE_SIZE = 20;
    var statusNames = {
        queued: '排队中',
        running: '翻译中',
        completed: '已完成',
        failed: '失败',
        cancelled: '已暂停'
    };

    function esc(value) {
        return String(value === null || value === undefined ? '' : value)
            .replace(/&/g, '&amp;')
            .replace(/</g, '&lt;')
            .replace(/>/g, '&gt;')
            .replace(/"/g, '&quot;')
            .replace(/'/g, '&#39;');
    }

    function setButtonLabel(btn, text) {
        if (!btn) return;
        var span = btn.querySelector('span');
        if (span) span.textContent = text;
        else btn.textContent = text;
    }

    function showToast(message, isError) {
        var el = document.createElement('div');
        el.className = isError ? 'ai-toast ai-toast-error' : 'ai-toast';
        el.textContent = message || '';
        document.body.appendChild(el);
        requestAnimationFrame(function () { el.classList.add('show'); });
        setTimeout(function () {
            el.classList.remove('show');
            setTimeout(function () { if (el.parentNode) el.parentNode.removeChild(el); }, 260);
        }, 2200);
    }

    function animateRemove(el, done) {
        if (!el) {
            if (done) done();
            return;
        }
        var height = el.offsetHeight;
        el.style.overflow = 'hidden';
        el.style.height = height + 'px';
        el.style.transition = 'height .25s ease, opacity .25s ease, margin .25s ease, padding .25s ease';
        requestAnimationFrame(function () {
            el.style.height = '0px';
            el.style.opacity = '0';
            el.style.marginTop = '0px';
            el.style.marginBottom = '0px';
            el.style.paddingTop = '0px';
            el.style.paddingBottom = '0px';
        });
        setTimeout(function () {
            if (el.parentNode) el.parentNode.removeChild(el);
            if (done) done();
        }, 280);
    }

    function rerenderItemsLocal(view) {
        if (view._aiLastGroups) renderGroups(view, view._aiLastGroups, view._aiLastTargetLanguage || getTargetLanguage(view));
    }

    function removeLocalItem(view, itemId) {
        var groups = view._aiLastGroups || [];
        var next = [];
        groups.forEach(function (g) {
            if (g.movie) {
                if (g.movie.item.Id !== itemId) next.push(g);
            } else {
                g.episodes = g.episodes.filter(function (en) { return en.item.Id !== itemId; });
                if (g.episodes.length) next.push(g);
            }
        });
        view._aiLastGroups = next;
        rerenderItemsLocal(view);
    }

    function middleEllipsis(text, maxLen) {
        text = String(text || '');
        if (text.length <= maxLen) return text;
        var keepStart = Math.floor(maxLen * 0.3);
        var keepEnd = maxLen - keepStart - 1;
        return text.slice(0, keepStart) + '…' + text.slice(text.length - keepEnd);
    }

    function aiApi(method, path, body) {
        return new Promise(function (resolve, reject) {
            var url;
            try {
                // ApiClient.getUrl 会自动加上 /emby 前缀，这里传入相对 API 路径
                url = ApiClient.getUrl(path);
            } catch (e) {
                url = '/emby/' + path;
            }
            var token = '';
            try {
                token = ApiClient.accessToken ? ApiClient.accessToken() : '';
                if (token) {
                    url += (url.indexOf('?') >= 0 ? '&' : '?') + 'api_key=' + encodeURIComponent(token);
                }
            } catch (e2) { }
            if (method === 'GET') {
                url += (url.indexOf('?') >= 0 ? '&' : '?') + '_ts=' + Date.now();
            }

            var xhr = new XMLHttpRequest();
            xhr.open(method, url, true);
            if (token) {
                try { xhr.setRequestHeader('X-Emby-Token', token); } catch (e4) { }
            }
            if (body !== undefined && body !== null) {
                xhr.setRequestHeader('Content-Type', 'application/json');
            }
            xhr.onreadystatechange = function () {
                if (xhr.readyState !== 4) return;
                var text = xhr.responseText || '';
                var data = null;
                try { data = text ? JSON.parse(text) : null; } catch (e3) { data = null; }
                if (xhr.status >= 200 && xhr.status < 300) {
                    if (data !== null) resolve(data);
                    else reject(new Error(text || ('HTTP ' + xhr.status)));
                } else {
                    var msg = (data && (data.Error || data.Message || data.error)) || text || ('HTTP ' + xhr.status);
                    reject(new Error(typeof msg === 'string' ? msg : JSON.stringify(msg)));
                }
            };
            xhr.onerror = function () { reject(new Error('网络请求失败')); };
            xhr.send(body !== undefined && body !== null ? JSON.stringify(body) : null);
        });
    }

    function val(view, selector) {
        var el = view.querySelector(selector);
        return el ? el.value : '';
    }

    function intVal(view, selector, def) {
        var v = parseInt(val(view, selector), 10);
        return isNaN(v) ? def : v;
    }

    function setSelectValue(select, value, fallback) {
        if (!select) return;
        var v = value || fallback || '';
        var exists = false;
        for (var i = 0; i < select.options.length; i++) {
            if (select.options[i].value === v) { exists = true; break; }
        }
        if (!exists && v) {
            var opt = document.createElement('option');
            opt.value = v;
            opt.textContent = v;
            select.appendChild(opt);
        }
        select.value = v;
    }

    function getTargetLanguage(view) {
        var el = view.querySelector('#selTargetLanguage');
        return el && el.value ? el.value : 'zh-CN';
    }

    function setListStatus(view, text, isError) {
        var el = view.querySelector('#listStatus');
        if (!el) return;
        el.textContent = text || '';
        el.className = isError ? 'ai-status err' : 'ai-status';
    }

    function setTestResult(view, ok, text) {
        var el = view.querySelector('#testResult');
        if (!el) return;
        el.style.color = ok ? '#2e7d32' : '#e53935';
        el.textContent = text || '';
    }

    // ---------- 标签页 ----------

    function switchTab(view, name) {
        if (view._aiActiveTab === name && view._aiTabInited) return;
        view._aiActiveTab = name;
        view._aiTabInited = true;
        Array.prototype.forEach.call(view.querySelectorAll('.ai-tab-btn'), function (b) {
            var active = b.getAttribute('data-tab') === name;
            b.classList.toggle('active', active);
            b.setAttribute('aria-selected', active ? 'true' : 'false');
            b.setAttribute('tabindex', active ? '0' : '-1');
        });
        var tabBar = view.querySelector('.ai-tabs');
        var indicator = tabBar && tabBar.querySelector('.ai-tab-indicator');
        var activeButton = tabBar && tabBar.querySelector('.ai-tab-btn.active');
        if (indicator && activeButton) {
            indicator.style.width = activeButton.offsetWidth + 'px';
            indicator.style.transform = 'translateX(' + (activeButton.offsetLeft - 4) + 'px)';
        }
        Array.prototype.forEach.call(view.querySelectorAll('.ai-tab-panel'), function (p) {
            p.hidden = p.getAttribute('data-tab-panel') !== name;
        });
        if (name === 'manage') {
            if (!view._aiItemsLoaded) loadItems(view);
        } else if (name === 'jobs') {
            loadJobs(view);
        } else if (name === 'settings') {
            loadConfig(view);
        } else if (name === 'about') {
            loadAbout(view);
        }
    }

    // ---------- 设置 ----------

    function setModelStatus(view, text, isError) {
        var el = view.querySelector('#modelStatus');
        if (!el) return;
        el.textContent = text || '';
        el.className = isError ? 'ai-hint err' : 'ai-hint';
        el.hidden = !text;
    }

    function populateModelSelect(view, models, selected) {
        var sel = view.querySelector('#selModel');
        var list = (models || []).slice();
        var current = selected || '';
        if (current && list.indexOf(current) < 0) list.unshift(current);
        if (!list.length) {
            sel.innerHTML = '<option value=""></option>';
            return;
        }
        var html = '';
        list.forEach(function (m) {
            html += '<option value="' + esc(m) + '">' + esc(m) + '</option>';
        });
        sel.innerHTML = html;
        sel.value = current && list.indexOf(current) >= 0 ? current : list[0];
    }

    function getSelectedModel(view) {
        var sel = view.querySelector('#selModel');
        if (sel && sel.value) return sel.value;
        return view._aiSavedModel || '';
    }

    function fillForm(view, config) {
        view.querySelector('#txtEndpoint').value = config.Endpoint || '';
        view.querySelector('#txtApiKey').value = config.ApiKey || '';
        view._aiSavedModel = config.Model || '';
        populateModelSelect(view, view._aiModels || [], view._aiSavedModel);
        view._aiModelsKey = null;
        setModelStatus(view, '', false);
        setSelectValue(view.querySelector('#selDefaultTargetLanguage'), config.TargetLanguage || 'zh-CN', 'zh-CN');
        view.querySelector('#txtExtraPrompt').value = config.ExtraPrompt || '';
        view.querySelector('#txtBatchSize').value = config.BatchSize || 40;
        view.querySelector('#txtMaxCharsPerRequest').value = config.MaxCharsPerRequest || 6000;
        view.querySelector('#txtTimeoutSeconds').value = config.TimeoutSeconds || 120;
        view.querySelector('#txtMaxHistoryJobs').value = config.MaxHistoryJobs || 500;
        view.querySelector('#txtTaskConcurrency').value = config.TaskConcurrency || 5;
        view.querySelector('#chkAutoTranslateMissing').checked = !!config.AutoTranslateMissing;
        view.querySelector('#txtAutoTranslateMaxItems').value = config.AutoTranslateMaxItems || 3;
        view.querySelector('#txtAutoTranslateEndpoint').value = config.AutoTranslateEndpoint || '';
        view.querySelector('#txtAutoTranslateApiKey').value = config.AutoTranslateApiKey || '';
        view.querySelector('#txtAutoTranslateModel').value = config.AutoTranslateModel || '';
        view.querySelector('#chkAutoSkipFailed').checked = config.AutoTranslateSkipFailed !== false;
        view.querySelector('#chkAutoSkipUntranslatable').checked = config.AutoTranslateSkipUntranslatable !== false;
        view.querySelector('#chkAutoTranslateOnPlayback').checked = !!config.AutoTranslateOnPlayback;
    }

    function loadModels(view, force) {
        var endpoint = val(view, '#txtEndpoint').trim();
        var apiKey = val(view, '#txtApiKey');
        var selected = getSelectedModel(view);
        if (!endpoint) {
            setModelStatus(view, '请先填写服务端点', true);
            return Promise.resolve();
        }
        var key = endpoint + '\n' + apiKey;
        if (!force && view._aiModelsKey === key && (view._aiModels || []).length) return Promise.resolve();
        setModelStatus(view, '正在获取模型列表...', false);
        return aiApi('POST', 'AiSubtitle/Models', { Endpoint: endpoint, ApiKey: apiKey }).then(function (res) {
            if (res && res.Success && res.Models && res.Models.length) {
                view._aiModels = res.Models;
                view._aiModelsKey = key;
                populateModelSelect(view, view._aiModels, selected || view._aiSavedModel);
                setModelStatus(view, '', false);
            } else {
                setModelStatus(view, (res && res.Error) || '获取模型列表失败', true);
                populateModelSelect(view, view._aiModels || [], selected || view._aiSavedModel);
            }
        }, function (err) {
            setModelStatus(view, '获取模型列表失败: ' + (err && err.message ? err.message : err), true);
            populateModelSelect(view, view._aiModels || [], selected || view._aiSavedModel);
        });
    }

    function scheduleModelRefresh(view) {
        if (view._aiModelTimer) clearTimeout(view._aiModelTimer);
        view._aiModelTimer = setTimeout(function () {
            view._aiModelTimer = null;
            loadModels(view, false);
        }, 600);
    }

    function loadConfig(view) {
        loading.show();
        return ApiClient.getPluginConfiguration(pluginUniqueId).then(function (config) {
            view._aiConfig = config;
            fillForm(view, config);
            setTestResult(view, true, '');
            loading.hide();
            return loadModels(view, false);
        }, function (err) {
            loading.hide();
            setTestResult(view, false, '读取配置失败: ' + (err && err.message ? err.message : err));
        });
    }

    function submitSettings(view) {
        loading.show();
        return ApiClient.getPluginConfiguration(pluginUniqueId).then(function (config) {
            config.Endpoint = val(view, '#txtEndpoint').trim();
            config.ApiKey = val(view, '#txtApiKey');
            config.Model = getSelectedModel(view).trim();
            config.TargetLanguage = val(view, '#selDefaultTargetLanguage').trim() || 'zh-CN';
            config.ExtraPrompt = val(view, '#txtExtraPrompt');
            config.BatchSize = intVal(view, '#txtBatchSize', 40);
            config.MaxCharsPerRequest = intVal(view, '#txtMaxCharsPerRequest', 6000);
            config.TimeoutSeconds = intVal(view, '#txtTimeoutSeconds', 120);
            config.MaxHistoryJobs = Math.max(20, Math.min(5000, intVal(view, '#txtMaxHistoryJobs', 500)));
            config.TaskConcurrency = Math.max(1, Math.min(10, intVal(view, '#txtTaskConcurrency', 5)));
            config.AutoTranslateMissing = view.querySelector('#chkAutoTranslateMissing').checked;
            config.AutoTranslateMaxItems = intVal(view, '#txtAutoTranslateMaxItems', 3);
            config.AutoTranslateEndpoint = val(view, '#txtAutoTranslateEndpoint').trim();
            config.AutoTranslateApiKey = val(view, '#txtAutoTranslateApiKey');
            config.AutoTranslateModel = val(view, '#txtAutoTranslateModel').trim();
            config.AutoTranslateSkipFailed = view.querySelector('#chkAutoSkipFailed').checked;
            config.AutoTranslateSkipUntranslatable = view.querySelector('#chkAutoSkipUntranslatable').checked;
            config.AutoTranslateOnPlayback = view.querySelector('#chkAutoTranslateOnPlayback').checked;
            if ((config.AutoTranslateMissing || config.AutoTranslateOnPlayback) &&
                (!(config.Endpoint || '').trim() || !(config.Model || '').trim())) {
                loading.hide();
                setTestResult(view, false, '启用自动翻译前请先配置服务端点和模型。');
                showToast('启用自动翻译前请先配置服务端点和模型', true);
                return;
            }
            return ApiClient.updatePluginConfiguration(pluginUniqueId, config).then(function (result) {
                view._aiConfig = config;
                view._aiSavedModel = config.Model;
                setSelectValue(view.querySelector('#selTargetLanguage'), config.TargetLanguage, 'zh-CN');
                if (Dashboard && Dashboard.processPluginConfigurationUpdateResult) {
                    Dashboard.processPluginConfigurationUpdateResult(result);
                } else {
                    loading.hide();
                }
            });
        }, function (err) {
            loading.hide();
            setTestResult(view, false, '保存失败: ' + (err && err.message ? err.message : err));
        });
    }

    // ---------- 翻译管理 ----------

    function isChineseTarget(lang) {
        var key = String(lang || '').trim().toLowerCase().replace(/_/g, '-');
        return key === 'zh' || key.indexOf('zh-') === 0 || key === 'zhcn' || key === 'zhtw' || key === 'zhhk' ||
            key === 'chi' || key === 'zho' || key === 'chs' || key === 'cht' || key === 'zhs' || key === 'zht' ||
            key.indexOf('chinese') >= 0 || key.indexOf('中文') >= 0 || key.indexOf('简中') >= 0 ||
            key.indexOf('简体') >= 0 || key.indexOf('簡體') >= 0 || key.indexOf('simplified') >= 0 ||
            key.indexOf('traditional') >= 0 || key.indexOf('mandarin') >= 0 || key.indexOf('cantonese') >= 0;
    }

    function isChineseStream(s) {
        return isChineseTarget(s.Language) || isChineseTarget(s.DisplayLanguage) || isChineseTarget(s.Title);
    }

    function formatTitle(item) {
        if (item.SeriesName) {
            var se = '';
            if (item.SeasonNumber !== null && item.SeasonNumber !== undefined) {
                se += 'S' + String(item.SeasonNumber).padStart(2, '0');
            }
            if (item.EpisodeNumber !== null && item.EpisodeNumber !== undefined) {
                se += 'E' + String(item.EpisodeNumber).padStart(2, '0');
            }
            return item.SeriesName + ' ' + se + ' - ' + item.Name;
        }
        return (item.Name || '(未命名)') + (item.ProductionYear ? ' (' + item.ProductionYear + ')' : '');
    }

    function buildItemHtml(item, visibleSubs, subtitleCount, title) {
        var badges = '';
        if (item.IsIgnored) {
            badges += '<span class="ai-badge ai-badge-ignored">已忽略</span>';
        }
        if (item.HasTargetSubtitle) {
            badges += '<span class="ai-badge ai-badge-ok">已有目标语言字幕</span>';
        }
        if (item.HasAiSubtitle) {
            badges += '<span class="ai-badge ai-badge-ai">已有 AI 翻译</span>';
        }
        visibleSubs.forEach(function (s) {
            var cls = 'ai-badge';
            if (!s.IsText) cls += ' ai-badge-warn';
            else if (s.MatchesTarget) cls += ' ai-badge-ok';
            var label = (s.DisplayLanguage || s.Language || '未知') +
                ' · ' + (s.Codec || '?') +
                ' · ' + (s.IsExternal ? '外挂' : '内嵌') +
                (s.IsForced ? ' · Forced' : '') +
                (s.IsText ? '' : ' · 图形');
            badges += '<span class="' + cls + '">' + esc(label) + '</span>';
        });
        if (!subtitleCount) {
            badges += '<span class="ai-badge ai-badge-err">无字幕流</span>';
        }

        var options = '<option value="">自动选择</option>';
        visibleSubs.forEach(function (s) {
            if (!s.IsText) return;
            var label2 = (s.DisplayLanguage || s.Language || '未知') +
                ' · ' + (s.Codec || '?') +
                ' · ' + (s.IsExternal ? '外挂' : '内嵌') +
                (s.IsForced ? ' · Forced' : '') +
                (s.Title ? ' · ' + s.Title : '');
            options += '<option value="' + s.Index + '">' + esc(label2) + '</option>';
        });

        var canTranslate = visibleSubs.some(function (s) { return s.IsText; });
        var disabled = !canTranslate;
        var ignoreBtn = '<button type="button" class="raised button-alt emby-button ai-ignore-btn" data-item-id="' + esc(item.Id) + '" title="' + (item.IsIgnored ? '取消忽略' : '忽略条目') + '" aria-label="' + (item.IsIgnored ? '取消忽略' : '忽略条目') + '"><i class="md-icon ai-btn-icon">' + (item.IsIgnored ? 'visibility' : 'visibility_off') + '</i><span>'  + '</span></button>';
        return '<div class="ai-list-item" data-item-id="' + esc(item.Id) + '">' +
            '<div class="ai-item-main">' +
            '<div class="ai-item-title">' + esc(title) + '</div>' +
            '<div class="ai-item-path" title="' + esc(item.Path || '') + '">' + esc(middleEllipsis(item.Path || '', 80)) + '</div>' +
            '<div class="ai-badges">' + badges + '</div>' +
            '</div>' +
            '<div class="ai-item-actions">' +
            '<div class="selectContainer ai-source-container">' +
            '<select is="emby-select" class="emby-select-withcolor ai-source-select"' + (disabled ? ' disabled="disabled"' : '') + '>' + options + '</select>' +
            '</div>' +
            ignoreBtn +
            '<button type="button" class="raised button-submit emby-button ai-translate-btn"' + (disabled ? ' disabled="disabled"' : '') + '>' + '<i class="md-icon ai-btn-icon">' + (disabled ? 'block' : 'translate') + '</i><span>' + (disabled ? '无文本字幕' : 'AI 翻译') + '</span></button>' +
            '</div>' +
            '</div>';
    }

    function formatEpisodeTitle(item) {
        var se = '';
        if (item.SeasonNumber !== null && item.SeasonNumber !== undefined) {
            se += 'S' + String(item.SeasonNumber).padStart(2, '0');
        }
        if (item.EpisodeNumber !== null && item.EpisodeNumber !== undefined) {
            se += 'E' + String(item.EpisodeNumber).padStart(2, '0');
        }
        return (se ? se + ' ' : '') + (item.Name || '');
    }

    function buildGroups(items, targetIsChinese) {
        var groups = [];
        var seriesGroups = {};
        items.forEach(function (item) {
            var subtitleCount = (item.Subtitles || []).length;
            var visibleSubs = (item.Subtitles || []).filter(function (s) {
                return !(targetIsChinese && isChineseStream(s));
            });
            var entry = { item: item, visibleSubs: visibleSubs, subtitleCount: subtitleCount };
            if (item.SeriesName) {
                var key = item.SeriesId || item.SeriesName;
                var g = seriesGroups[key];
                if (!g) {
                    g = { seriesName: item.SeriesName, seriesKey: key, episodes: [] };
                    seriesGroups[key] = g;
                    groups.push(g);
                }
                g.episodes.push(entry);
            } else {
                groups.push({ movie: entry });
            }
        });
        return groups;
    }

    function renderGroups(view, groups, targetLanguage) {
        var container = view.querySelector('#itemsContainer');
        view._aiLastGroups = groups;
        view._aiLastTargetLanguage = targetLanguage;
        if (!groups.length) {
            container.innerHTML = '<div class="ai-card ai-empty">没有找到符合条件的影片/剧集。<br/>可以尝试取消勾选“仅显示缺少目标语言字幕”或清空搜索词后再查询。</div>';
            return;
        }

        var itemMap = {};
        view._aiItemMap = itemMap;
        view._aiSeriesKeys = [];
        var html = '';
        groups.forEach(function (g) {
            if (g.movie) {
                itemMap[g.movie.item.Id] = g.movie.item;
                html += buildItemHtml(g.movie.item, g.movie.visibleSubs, g.movie.subtitleCount, formatTitle(g.movie.item));
                return;
            }
            g.episodes.forEach(function (e) { itemMap[e.item.Id] = e.item; });
            if (g.episodes.length === 1) {
                var single = g.episodes[0];
                html += buildItemHtml(single.item, single.visibleSubs, single.subtitleCount, formatTitle(single.item));
                return;
            }

            var seriesIdx = view._aiSeriesKeys.length;
            view._aiSeriesKeys.push(g.seriesKey);
            var expanded = !!(view._aiExpandedSeries && view._aiExpandedSeries[g.seriesKey]);
            var allIgnored = g.episodes.every(function (e) { return !!e.item.IsIgnored; });
            var translateCount = g.episodes.filter(function (e) {
                return e.visibleSubs.some(function (s) { return s.IsText; });
            }).length;

            html += '<div class="ai-series-group">' +
                '<div class="ai-series-head">' +
                '<div class="ai-series-title">' + esc(g.seriesName) + ' <span class="ai-badge">共 ' + g.episodes.length + ' 集</span></div>' +
                (allIgnored ? '<span class="ai-badge ai-badge-ignored">已忽略</span>' : '') +
                (translateCount > 0
                    ? '<span class="ai-badge ai-badge-ai">' + translateCount + ' 集可翻译</span>'
                    : '<span class="ai-badge ai-badge-warn">无可翻译字幕</span>') +
                '<button type="button" class="raised button-alt emby-button ai-ignore-series-btn" data-series-idx="' + seriesIdx + '" title="' + (allIgnored ? '取消忽略剧集' : '忽略整个剧集') + '" aria-label="' + (allIgnored ? '取消忽略剧集' : '忽略整个剧集') + '"><i class="md-icon ai-btn-icon">' + (allIgnored ? 'visibility' : 'visibility_off') + '</i><span>' + '</span></button>' +
                '<button type="button" class="raised button-alt emby-button ai-series-toggle" data-series-idx="' + seriesIdx + '" title="' + (expanded ? '收起剧集' : '展开剧集') + '" aria-label="' + (expanded ? '收起剧集' : '展开剧集') + '">' +
                '<i class="md-icon ai-btn-icon">' + (expanded ? 'expand_less' : 'expand_more') + '</i><span>' + '</span></button>' +
                '</div>' +
                '<div class="ai-series-body"' + (expanded ? '' : ' hidden') + '>';
            g.episodes.forEach(function (e) {
                html += buildItemHtml(e.item, e.visibleSubs, e.subtitleCount, formatEpisodeTitle(e.item));
            });
            html += '</div></div>';
        });

        container.innerHTML = html;
        try {
            if (window.customElements && customElements.upgrade) customElements.upgrade(container);
        } catch (e) { }
    }

    function loadItems(view) {
        var targetLanguage = getTargetLanguage(view);
        var search = val(view, '#txtSearch').trim();
        var onlyMissing = view.querySelector('#chkOnlyMissing').checked;
        var includeIgnored = !view.querySelector('#chkNoIgnored').checked;
        view._aiIncludeIgnored = includeIgnored;
        var targetIsChinese = isChineseTarget(targetLanguage);
        var maxGroups = 50;
        var pageSize = 200;
        var collected = [];
        var startIndex = 0;
        view._aiItemsLoaded = true;
        setListStatus(view, '正在查询媒体库...', false);
        view.querySelector('#itemsContainer').innerHTML = '';
        loading.show();

        function fetchNext() {
            var url = 'AiSubtitle/Items?Limit=' + pageSize + '&StartIndex=' + startIndex +
                '&TargetLanguage=' + encodeURIComponent(targetLanguage) +
                '&Search=' + encodeURIComponent(search) +
                '&OnlyMissing=' + (onlyMissing ? 'true' : 'false') +
                '&IncludeIgnored=' + (includeIgnored ? 'true' : 'false');
            return aiApi('GET', url).then(function (data) {
                if (!data || !data.Success) {
                    loading.hide();
                    setListStatus(view, '查询失败: ' + ((data && data.Error) || '未知错误'), true);
                    return;
                }
                var pageItems = data.Items || [];
                collected = collected.concat(pageItems);
                startIndex += pageItems.length;
                var groups = buildGroups(collected, targetIsChinese);
                if (groups.length < maxGroups && !data.Exhausted && pageItems.length >= pageSize && startIndex < 2000) {
                    return fetchNext();
                }
                loading.hide();
                var total = groups.length;
                var visible = groups.slice(0, maxGroups);
                renderGroups(view, visible, targetLanguage);
                if (total > maxGroups) {
                    setListStatus(view, '显示前 ' + maxGroups + ' 条结果，可使用搜索缩小范围。', false);
                } else {
                    setListStatus(view, '共 ' + total + ' 条。', false);
                }
            }, function (err) {
                loading.hide();
                setListStatus(view, '查询失败: ' + (err && err.message ? err.message : err), true);
            });
        }

        return fetchNext();
    }

    function openConfigModal(view, missing) {
        var modal = view._aiConfigModal || document.getElementById('configModal');
        if (!modal) return;
        var text = missing
            ? '尚未配置：' + missing + '。\n请先在“插件设置”中配置服务端点与模型后再进行翻译。'
            : '请先在“插件设置”中配置服务端点、API 密钥和模型后再进行翻译。';
        modal.querySelector('#configModalText').textContent = text;
        modal.hidden = false;
    }

    function submitTranslate(view, btn) {
        var cfg = view._aiConfig;
        if (cfg) {
            var missing = [];
            if (!(cfg.Endpoint || '').trim()) missing.push('服务端点');
            if (!(cfg.Model || '').trim()) missing.push('模型');
            if (missing.length) {
                openConfigModal(view, missing.join('、'));
                return;
            }
        }
        var row = btn.closest('[data-item-id]');
        if (!row) return;
        var itemId = row.getAttribute('data-item-id');
        var select = row.querySelector('.ai-source-select');
        var sourceIndex = null;
        if (select && select.value !== '') {
            sourceIndex = parseInt(select.value, 10);
            if (isNaN(sourceIndex)) sourceIndex = null;
        }
        var targetLanguage = getTargetLanguage(view);
        btn.disabled = true;
        btn.textContent = '提交中...';
        aiApi('POST', 'AiSubtitle/Translate', {
            ItemId: itemId,
            TargetLanguage: targetLanguage || null,
            SourceStreamIndex: sourceIndex
        }).then(function (res) {
            if (res && res.Success) {
                setListStatus(view, '已创建翻译任务，可在“翻译任务”标签页查看进度。', false);
                view._aiJobsPage = 1;
                btn.disabled = true;
                btn.textContent = '已添加任务';
                updateJobCount(view);
            } else {
                var errMsg = (res && res.Error) || '未知错误';
                if (errMsg.indexOf('尚未配置') >= 0) {
                    openConfigModal(view, null);
                    setListStatus(view, '', false);
                } else {
                    setListStatus(view, '创建翻译任务失败: ' + errMsg, true);
                }
                btn.disabled = false;
                btn.textContent = 'AI 翻译';
            }
        }, function (err) {
            setListStatus(view, '创建翻译任务失败: ' + (err && err.message ? err.message : err), true);
            btn.disabled = false;
            btn.textContent = 'AI 翻译';
        });
    }

    // ---------- 翻译任务 ----------

    function updateJobCount(view) {
        aiApi('GET', 'AiSubtitle/Jobs?StartIndex=0&Limit=1').then(function (data) {
            if (!data || !data.Success) return;
            var active = Number(data.ActiveCount || 0);
            renderJobBadge(view, active);
            if (active > 0) startPolling(view);
            else stopPolling(view);
        }, function () { });
    }

    function renderJobBadge(view, active) {
        var badge = view.querySelector('#tabJobCount');
        if (badge) badge.textContent = active > 0 ? String(active) : '';
    }

    function formatDateTime(value) {
        if (!value) return '-';
        var d = new Date(value);
        if (isNaN(d.getTime())) return String(value);
        function p(n) { return String(n).padStart(2, '0'); }
        return d.getFullYear() + '-' + p(d.getMonth() + 1) + '-' + p(d.getDate()) + ' ' +
            p(d.getHours()) + ':' + p(d.getMinutes()) + ':' + p(d.getSeconds());
    }

    function formatNumber(n) {
        n = Number(n || 0);
        return n.toLocaleString('en-US');
    }

    function renderPager(view, total) {
        var pager = view.querySelector('#jobsPager');
        if (!pager) return;
        var totalPages = Math.max(1, Math.ceil(total / JOB_PAGE_SIZE));
        var page = view._aiJobsPage || 1;
        if (page > totalPages) page = totalPages;
        view._aiJobsPage = page;
        if (total <= JOB_PAGE_SIZE) {
            pager.hidden = true;
            return;
        }
        pager.hidden = false;
        view.querySelector('#jobsPageInfo').textContent = '第 ' + page + ' / ' + totalPages + ' 页，共 ' + total + ' 条';
        view.querySelector('#btnJobsPrev').disabled = page <= 1;
        view.querySelector('#btnJobsNext').disabled = page >= totalPages;
    }

    function renderJobs(view, data) {
        var container = view.querySelector('#jobsContainer');
        var jobs = (data && data.Jobs) || [];
        view._aiLastJobs = jobs;
        var totalCount = (data && typeof data.TotalCount === 'number') ? data.TotalCount : jobs.length;
        renderPager(view, totalCount);
        if (!jobs.length) {
            container.innerHTML = '<div class="ai-empty">暂无翻译任务。在“翻译管理”中选择影片并点击“AI 翻译”即可创建任务。</div>';
            return;
        }

        var html = '';
        jobs.forEach(function (job) {
            var name = job.SeriesName ? (job.SeriesName + ' - ' + job.ItemName) : job.ItemName;
            var percent = 0;
            if (job.TotalCues > 0) {
                percent = Math.min(100, Math.round(job.TranslatedCues * 1000 / job.TotalCues) / 10);
            } else if (job.Status === 'completed') {
                percent = 100;
            }
            var status = statusNames[job.Status] || job.Status || '';
            var statusClass = job.Status === 'completed' ? 'ai-status-completed'
                : job.Status === 'failed' ? 'ai-status-failed'
                : (job.Status === 'running' || job.Status === 'queued') ? 'ai-status-running'
                : 'ai-status-cancelled';
            var detail = '';
            if (job.Status === 'failed') detail = job.Error || '';
            else if (job.Status === 'completed') detail = job.OutputPath || '';

            var active = job.Status === 'queued' || job.Status === 'running';
            var logOpen = !!(view._aiOpenJobLogs && view._aiOpenJobLogs[job.Id]);
            var isFailed = job.Status === 'failed';
            var logLabel = isFailed
                ? (logOpen ? '收起错误' : '查看错误')
                : (logOpen ? '收起日志' : '查看日志');
            var logIcon = isFailed ? 'error_outline' : 'description';
            var logTitle = isFailed ? '查看错误信息和任务日志' : (logOpen ? '收起任务日志' : '查看任务日志');

            var actions = '<button type="button" class="raised button-alt emby-button ai-view-btn" data-job-id="' + esc(job.Id) + '" title="查看字幕（源字幕与 AI 翻译对比）">' +
                '<i class="md-icon ai-btn-icon">visibility</i><span>查看字幕</span></button>' +
                '<button type="button" class="raised button-alt emby-button ai-log-btn" data-job-id="' + esc(job.Id) + '" title="' + logTitle + '">' +
                '<i class="md-icon ai-btn-icon">' + logIcon + '</i><span>' + logLabel + '</span></button>';
            if (job.Status === 'cancelled' || job.Status === 'failed') { actions += '<button type="button" class="raised button-alt emby-button ai-resume-btn" data-job-id="' + esc(job.Id) + '" title="恢复翻译"><i class="md-icon ai-btn-icon">restart_alt</i><span>恢复</span></button>'; }
            if (active) {
                actions += '<button type="button" class="raised button-alt emby-button ai-cancel-btn" data-job-id="' + esc(job.Id) + '" title="暂停翻译任务">' +
                    '<i class="md-icon ai-btn-icon">pause</i><span>暂停</span></button>';
            }
            actions += '<button type="button" class="raised button-alt emby-button ai-delete-btn" data-job-id="' + esc(job.Id) + '" title="' +
                (active ? '任务进行中，暂停后可删除' : '删除任务记录') + '"' +
                (active ? ' disabled="disabled"' : '') + '><i class="md-icon ai-btn-icon">delete</i><span>删除</span></button>';

            var progressRow = '';
            if (job.TotalCues > 0 || active || job.Status === 'completed') {
                progressRow = '<div class="ai-job-progress-row">' +
                    '<progress class="ai-progress" max="100" value="' + percent + '"></progress>' +
                    '<span>' + percent + '%（' + (job.TranslatedCues || 0) + '/' + (job.TotalCues || 0) + '）</span>' +
                    '</div>';
            }

            html += '<div class="ai-job-item" data-job-id="' + esc(job.Id) + '">' +
                '<div class="ai-job-head">' +
                '<div class="ai-job-title-wrap">' +
                '<div class="ai-job-title">' + esc(name || '') + '</div>' +
                '<span class="ai-status-badge ' + statusClass + '">' + esc(status) + '</span>' +
                '</div>' +
                '<div class="ai-job-actions">' + actions + '</div>' +
                '</div>' +
                progressRow +
                '<div class="ai-job-meta">' +
                '<span class="ai-meta-item">开始时间：' + esc(formatDateTime(job.StartedAt || job.CreatedAt)) + '</span>' +
                '<span class="ai-meta-item">目标语言：' + esc(job.TargetLanguage || '-') + '</span>' +
                '<span class="ai-meta-item ai-token-item" title="输入 tokens：' + formatNumber(job.PromptTokens) + '"><i class="md-icon ai-meta-icon">login</i>' + formatNumber(job.PromptTokens) + '</span>' +
                '<span class="ai-meta-item ai-token-item" title="输出 tokens：' + formatNumber(job.CompletionTokens) + '"><i class="md-icon ai-meta-icon">logout</i>' + formatNumber(job.CompletionTokens) + '</span>' +
                '<span class="ai-meta-item ai-token-item" title="总计 tokens：' + formatNumber(job.TotalTokens) + '"><i class="md-icon ai-meta-icon">functions</i>' + formatNumber(job.TotalTokens) + '</span>' +
                '</div>';
            if (detail) {
                html += '<div class="ai-job-detail" title="' + esc(detail) + '">' + esc(middleEllipsis(detail, 100)) + '</div>';
            }
            if (logOpen) {
                var logLines = (job.Log && job.Log.length) ? job.Log.join('\n') : ((job.Error ? job.Error : '') || '暂无日志');
                html += '<pre class="ai-job-log">' + esc(logLines) + '</pre>';
            }
            html += '</div>';
        });
        container.innerHTML = html;
    }

    function loadJobs(view) {
        var page = view._aiJobsPage || 1;
        if (page < 1) page = 1;
        view._aiJobsPage = page;
        var startIndex = (page - 1) * JOB_PAGE_SIZE;
        return aiApi('GET', 'AiSubtitle/Jobs?StartIndex=' + startIndex + '&Limit=' + JOB_PAGE_SIZE).then(function (data) {
            if (!data || !data.Success) {
                view.querySelector('#jobsContainer').innerHTML = '<div class="ai-empty">读取任务失败: ' + esc((data && data.Error) || '') + '</div>';
                return;
            }
            var jobs = data.Jobs || [];
            var total = Number(data.TotalCount || 0);
            var totalPages = Math.max(1, Math.ceil(total / JOB_PAGE_SIZE));
            if (page > totalPages) {
                view._aiJobsPage = totalPages;
                return loadJobs(view);
            }
            if (!jobs.length && page > 1 && total > 0) {
                view._aiJobsPage = page - 1;
                return loadJobs(view);
            }
            var active = Number(data.ActiveCount || 0);
            renderJobBadge(view, active);
            renderJobs(view, data);
            if (active > 0) startPolling(view);
            else stopPolling(view);
        }, function (err) {
            view.querySelector('#jobsContainer').innerHTML = '<div class="ai-empty">读取任务失败: ' + esc(err && err.message ? err.message : err) + '</div>';
        });
    }

    function stopPolling(view) {
        if (view._aiPollTimer) {
            clearInterval(view._aiPollTimer);
            view._aiPollTimer = null;
        }
    }

    function startPolling(view) {
        if (view._aiPollTimer) return;
        view._aiPollTimer = setInterval(function () {
            if (!document.body.contains(view)) {
                stopPolling(view);
                return;
            }
            loadJobs(view);
        }, 2500);
    }

    // ---------- 视图 ----------

    function openDeleteModal(view, jobId) {
        var jobs = view._aiLastJobs || [];
        var job = jobs.filter(function (j) { return j.Id === jobId; })[0];
        if (!job) return;
        var modal = view._aiDeleteModal || document.getElementById('deleteModal');
        if (!modal) return;
        var name = job.SeriesName ? (job.SeriesName + ' - ' + job.ItemName) : job.ItemName;
        view._aiDeleteJobId = jobId;
        modal.querySelector('#deleteModalText').textContent = '确定删除任务「' + (name || '') + '」的记录吗？';
        var wrap = modal.querySelector('#deleteSubtitleWrap');
        var hasOutput = !!(job.OutputPath && job.Status === 'completed');
        wrap.hidden = !hasOutput;
        modal.querySelector('#chkDeleteSubtitle').checked = false;
        modal.hidden = false;
    }

    function appendCompareRows(body, cues) {
        var html = '';
        cues.forEach(function (cue) {
            html += '<div class="ai-compare-row" data-search="' + esc((cue.Timing || '') + ' ' + (cue.Source || '') + ' ' + (cue.Translation || '')) + '">' +
                '<div class="ai-compare-time">' + esc(cue.Timing || '') + '</div>' +
                '<div class="ai-compare-cols">' +
                '<div class="ai-compare-cell ai-compare-source" data-label="源字幕">' + esc(cue.Source || '') + '</div>' +
                '<div class="ai-compare-cell ai-compare-target" data-label="AI 翻译">' + esc(cue.Translation || '') + '</div>' +
                '</div>' +
                '</div>';
        });
        body.insertAdjacentHTML('beforeend', html);
    }

    function loadComparePage(view, jobId, startIndex, reset) {
        var modal = view._aiCompareModal || document.getElementById('compareModal');
        if (!modal) return;
        var state = view._aiCompareState;
        if (!state || state.busy) return;
        state.busy = true;

        var title = modal.querySelector('#compareTitle');
        var status = modal.querySelector('#compareStatus');
        var body = modal.querySelector('#compareBody');
        var sourceLang = modal.querySelector('#compareSourceLang');
        var targetLang = modal.querySelector('#compareTargetLang');
        var moreBtn = modal.querySelector('#btnCompareMore');

        if (reset) {
            title.textContent = '字幕对比';
            sourceLang.textContent = '';
            targetLang.textContent = '';
            status.hidden = false;
            status.className = 'ai-compare-status';
            status.textContent = '正在加载字幕对比...';
            body.innerHTML = '';
            body.scrollTop = 0;
        }
        moreBtn.hidden = true;

        aiApi('POST', 'AiSubtitle/Compare', { JobId: jobId, StartIndex: startIndex, Limit: 200, Filter: (modal.querySelector('#compareFilter') || {}).value || 'all' }).then(function (res) {
            state.busy = false;
            if (!res || !res.Success) {
                status.hidden = false;
                status.className = 'ai-compare-status err';
                status.textContent = '加载失败：' + ((res && res.Error) || '未知错误');
                return;
            }
            if (reset) {
                var filterSelect = modal.querySelector('#compareFilter');
                if (filterSelect) {
                    filterSelect.innerHTML = '<option value="all">全部字幕（' + (res.TotalCount || 0) + '）</option>' +
                        '<option value="completed">已完成（' + (res.CompletedCount || 0) + '）</option>' +
                        '<option value="incomplete">未完成（' + (res.IncompleteCount || 0) + '）</option>';
                    filterSelect.value = filterSelect.value || 'all';
                }
                title.textContent = res.ItemName || '字幕对比';
                sourceLang.textContent = res.SourceLanguage || '未知';
                targetLang.textContent = res.TargetLanguage || '';
                if (res.Note) {
                    status.hidden = false;
                    status.className = 'ai-compare-status';
                    status.textContent = res.Note;
                } else {
                    status.hidden = true;
                    status.textContent = '';
                }
            }
            var cues = res.Cues || [];
            if (reset && !cues.length) {
                body.innerHTML = '<div class="ai-compare-empty">没有可显示的字幕。</div>';
            } else if (cues.length) {
                appendCompareRows(body, cues);
            }
            state.startIndex = startIndex + cues.length;
            state.total = res.TotalCount || state.startIndex;
            moreBtn.hidden = !res.HasMore;
            moreBtn.disabled = false;
            setButtonLabel(moreBtn, res.HasMore ? '加载更多（' + state.startIndex + ' / ' + state.total + '）' : '加载更多');
        }, function (err) {
            state.busy = false;
            status.hidden = false;
            status.className = 'ai-compare-status err';
            status.textContent = '加载失败：' + (err && err.message ? err.message : err);
            if (!reset) {
                moreBtn.hidden = false;
                moreBtn.disabled = false;
                setButtonLabel(moreBtn, '加载更多');
            }
        });
    }

    function openCompareModal(view, jobId) {
        var modal = view._aiCompareModal || document.getElementById('compareModal');
        if (!modal) return;
        modal.hidden = false;
        var moreBtn = modal.querySelector('#btnCompareMore');
        if (moreBtn) moreBtn.hidden = true;
        view._aiCompareState = { jobId: jobId, startIndex: 0, total: 0, busy: false };
        var filter = modal.querySelector('#compareFilter');
        if (filter) {
            filter.value = 'all';
            filter.onchange = function () {
                var mode = filter.value || 'all';
                modal.querySelectorAll('.ai-compare-row').forEach(function (row) {
                    var translated = row.querySelector('.ai-compare-target');
                    var done = translated && translated.textContent.trim().length > 0;
                    row.hidden = mode === 'completed' ? !done : (mode === 'incomplete' ? done : false);
                });
                view._aiCompareState.startIndex = 0;
                loadComparePage(view, jobId, 0, true);
            };
        }
        var refresh = modal.querySelector('#btnCompareRefresh');
        if (refresh) refresh.onclick = function () { view._aiCompareState.startIndex = 0; loadComparePage(view, jobId, 0, true); };
        loadComparePage(view, jobId, 0, true);
    }

    var REPO_URL = 'https://github.com/zcq100/emby-ai-subtitle';
    var RELEASES_URL = REPO_URL + '/releases';

    function updateAboutIcon(view) {
        var img = view.querySelector('#aboutIcon');
        if (!img || img.getAttribute('data-loaded')) return;
        try {
            var url = ApiClient.getUrl('Plugins/' + pluginUniqueId + '/Thumb');
            var token = ApiClient.accessToken ? ApiClient.accessToken() : '';
            if (token) url += (url.indexOf('?') >= 0 ? '&' : '?') + 'api_key=' + encodeURIComponent(token);
            img.onerror = function () { img.style.display = 'none'; };
            img.src = url;
            img.setAttribute('data-loaded', '1');
        } catch (e) { }
    }

    function checkUpdate(view, silent) {
        if (view._aiUpdateBusy) return Promise.resolve();
        view._aiUpdateBusy = true;
        var status = view.querySelector('#updateStatus');
        if (!silent && status) {
            status.textContent = '正在检查更新...';
            status.className = 'ai-hint';
        }
        return aiApi('GET', 'AiSubtitle/CheckUpdate').then(function (res) {
            view._aiUpdateBusy = false;
            if (res && res.CurrentVersion) {
                var ver = view.querySelector('#aboutVersion');
                if (ver) ver.textContent = res.CurrentVersion;
                var verLink = view.querySelector('#aboutVersionLink');
                if (verLink) {
                    verLink.setAttribute('href', REPO_URL + '/releases/tag/v' + String(res.CurrentVersion).replace(/^v/i, ''));
                }
            }
            if (!res || !res.Success) {
                if (!silent && status) {
                    status.textContent = (res && res.Error) || '检查更新失败';
                    status.className = 'ai-hint err';
                }
                return;
            }
            view._aiUpdateInfo = res;
            var badge = view.querySelector('#tabAboutBadge');
            if (badge) badge.hidden = !res.HasUpdate;
            var result = view.querySelector('#updateResult');
            var updateText = view.querySelector('#updateText');
            var notes = view.querySelector('#updateNotes');
            var updateBtn = view.querySelector('#btnUpdateNow');
            if (res.HasUpdate) {
                if (status) {
                    status.textContent = '发现新版本 v' + res.LatestVersion;
                    status.className = 'ai-hint';
                }
                if (updateText) updateText.textContent = '当前版本 v' + res.CurrentVersion + '，最新版本 v' + res.LatestVersion;
                if (updateBtn && !view._aiUpdating) {
                    updateBtn.disabled = false;
                    setButtonLabel(updateBtn, '更新版本');
                }
                if (notes) {
                    if (res.ReleaseNotes) {
                        notes.textContent = res.ReleaseNotes;
                        notes.hidden = false;
                    } else {
                        notes.hidden = true;
                    }
                }
                if (result) result.hidden = false;
            } else {
                if (status) {
                    status.textContent = '已是最新版本（v' + (res.CurrentVersion || '-') + '）';
                    status.className = 'ai-hint';
                }
                if (result) result.hidden = true;
            }
        }, function (err) {
            view._aiUpdateBusy = false;
            if (!silent && status) {
                status.textContent = '检查更新失败：' + (err && err.message ? err.message : err);
                status.className = 'ai-hint err';
            }
        });
    }

    function selfUpdate(view) {
        if (view._aiUpdating) return;
        view._aiUpdating = true;
        var btn = view.querySelector('#btnUpdateNow');
        var status = view.querySelector('#updateStatus');
        if (btn) {
            btn.disabled = true;
            setButtonLabel(btn, '正在更新...');
        }
        if (status) {
            status.textContent = '正在下载并更新版本...';
            status.className = 'ai-hint';
        }
        aiApi('POST', 'AiSubtitle/Update', {}).then(function (res) {
            view._aiUpdating = false;
            if (res && res.Success && res.Updated) {
                if (status) {
                    status.textContent = '已更新到 v' + res.LatestVersion + '，请重启 Emby 后生效';
                    status.className = 'ai-hint';
                }
                var badge = view.querySelector('#tabAboutBadge');
                if (badge) badge.hidden = true;
                var result = view.querySelector('#updateResult');
                if (result) result.hidden = true;
                showToast('更新完成，请重启 Emby');
                var modal = view._aiRestartModal || document.getElementById('restartModal');
                if (modal) {
                    modal.querySelector('#restartModalText').textContent =
                        '插件已更新到 v' + (res.LatestVersion || '') + '，请重启 Emby Server 使新版本生效。';
                    modal.hidden = false;
                }
            } else if (res && res.Success && !res.Updated) {
                if (status) {
                    status.textContent = res.Message || '已是最新版本';
                    status.className = 'ai-hint';
                }
                checkUpdate(view, false);
            } else {
                if (btn) {
                    btn.disabled = false;
                    setButtonLabel(btn, '更新版本');
                }
                var errorText = (res && res.Error) || '更新失败';
                if (status) {
                    status.textContent = errorText;
                    status.className = 'ai-hint err';
                }
                showToast(errorText, true);
            }
        }, function (err) {
            view._aiUpdating = false;
            if (btn) {
                btn.disabled = false;
                setButtonLabel(btn, '更新版本');
            }
            var errorText = '更新失败：' + (err && err.message ? err.message : err);
            if (status) {
                status.textContent = errorText;
                status.className = 'ai-hint err';
            }
            showToast(errorText, true);
        });
    }

    function loadAbout(view) {
        updateAboutIcon(view);
        var ver = view.querySelector('#aboutVersion');
        aiApi('GET', 'AiSubtitle/Usage').then(function (u) { if (u && u.Success) { var set = function (id, value) { var n = view.querySelector(id); if (n) n.textContent = value; }; set('#usageTaskCount', (u.TaskCount || 0).toLocaleString() + ' 个'); set('#usageSubtitleLineCount', (u.SubtitleLineCount || 0).toLocaleString() + ' 条'); set('#usagePromptTokens', (u.PromptTokens || 0).toLocaleString()); set('#usageCompletionTokens', (u.CompletionTokens || 0).toLocaleString()); set('#usageTotalTokens', (u.TotalTokens || 0).toLocaleString()); var draw=function(){var d=((view._usagePeriod==='monthly'?u.Monthly:u.Daily)||[]).slice(- (view._usagePeriod==='monthly'?12:30));var svg=view.querySelector('#usageChart'),w=760,h=220,left=54,right=12,top=12,bottom=38,plotW=w-left-right,plotH=h-top-bottom,max=Math.max.apply(null,d.map(function(x){return x.Tokens;}).concat([1])),step=Math.ceil(max/4)||1;var html='<line x1="'+left+'" y1="'+top+'" x2="'+left+'" y2="'+(h-bottom)+'" stroke="var(--ai-chart-axis)" opacity=".35"/><line x1="'+left+'" y1="'+(h-bottom)+'" x2="'+(w-right)+'" y2="'+(h-bottom)+'" stroke="var(--ai-chart-axis)" opacity=".35"/>';for(var k=0;k<=4;k++){var value=step*k,y=h-bottom-(value/(step*4))*plotH;html+='<line x1="'+left+'" y1="'+y+'" x2="'+(w-right)+'" y2="'+y+'" stroke="var(--ai-chart-axis)" opacity=".1"/><text x="'+(left-6)+'" y="'+(y+4)+'" text-anchor="end" font-size="10" fill="var(--ai-chart-axis)">'+value.toLocaleString()+'</text>';}var bw=plotW/Math.max(d.length,1);d.forEach(function(x,i){var bh=x.Tokens/(step*4)*plotH,bx=left+i*bw+2;html+='<rect x="'+bx+'" y="'+(h-bottom-bh)+'" width="'+Math.max(2,bw-4)+'" height="'+bh+'" rx="3" fill="#6c7cff"><title>'+x.Period+' '+x.Tokens+' tokens，'+x.Tasks+' 个任务</title></rect>';if(d.length<=12||i%Math.ceil(d.length/6)===0)html+='<text x="'+(bx+bw/2)+'" y="'+(h-12)+'" text-anchor="middle" font-size="10" fill="var(--ai-chart-axis)">'+x.Period+'</text>';});svg.innerHTML=html;};view.querySelectorAll('.usage-period-btn').forEach(function(b){b.addEventListener('click',function(){view._usagePeriod=b.getAttribute('data-period');view.querySelectorAll('.usage-period-btn').forEach(function(x){x.classList.toggle('emby-button-active',x===b);});draw();});});view._usagePeriod='daily';var first=view.querySelector('.usage-period-btn[data-period="daily"]');if(first)first.classList.add('emby-button-active');draw(); } });
        return aiApi('GET', 'AiSubtitle/Version').then(function (res) {
            if (res && res.Success && ver) ver.textContent = res.CurrentVersion;
            var badge = view.querySelector('#tabAboutBadge');
            if (badge) badge.hidden = !(res && res.HasUpdate);
            var status = view.querySelector('#updateStatus');
            if (status && res && res.HasUpdate) status.textContent = '发现新版本 v' + res.LatestVersion;
        });
    }

    function applyThemeClass(view) {
        var root = document.documentElement;
        var body = document.body;
        var theme = (root.getAttribute('data-theme') || body.getAttribute('data-theme') || '').toLowerCase();
        var classes = ((root.className || '') + ' ' + (body.className || '')).toLowerCase();
        var explicitLight = theme.indexOf('light') >= 0 || /(^|\s)(light|theme-light)(\s|$)/.test(classes);
        var explicitDark = theme.indexOf('dark') >= 0 || /(^|\s)(dark|theme-dark)(\s|$)/.test(classes);
        // The plugin view can retain a white background even inside Emby's
        // dark shell. Do not sample the view or its parents, since that
        // misclassifies the active theme as light. Use Emby's root/body
        // theme variables and computed body styles instead.
        var rootStyle = window.getComputedStyle(root);
        var bodyStyle = window.getComputedStyle(body);
        var color = rootStyle.getPropertyValue('--theme-background') ||
            bodyStyle.getPropertyValue('--theme-background') || bodyStyle.backgroundColor;
        var match = (color || '').match(/rgba?\((\d+),\s*(\d+),\s*(\d+)/);
        if (!match) {
            var hex = (color || '').trim().match(/^#([0-9a-f]{6})$/i);
            if (hex) match = [hex[0], parseInt(hex[1].substr(0, 2), 16), parseInt(hex[1].substr(2, 2), 16), parseInt(hex[1].substr(4, 2), 16)];
        }
        var textColor = bodyStyle.color || bodyStyle.getPropertyValue('--theme-text-color-primary');
        var textMatch = (textColor || '').match(/rgba?\((\d+),\s*(\d+),\s*(\d+)/);
        var backgroundLight = match && ((Number(match[1]) * 299 + Number(match[2]) * 587 + Number(match[3]) * 114) / 1000 > 150);
        var textLight = textMatch && ((Number(textMatch[1]) * 299 + Number(textMatch[2]) * 587 + Number(textMatch[3]) * 114) / 1000 > 150);
        var light = explicitLight || (!explicitDark && !!backgroundLight && !textLight);
        view.classList.toggle('ai-light-theme', light);
        view.classList.toggle('ai-dark-theme', !light);
        // Compare and confirmation modals are moved to document.body so they
        // escape Emby's view stacking context. Keep the resolved theme on the
        // moved modal itself, otherwise the view-scoped selectors stop
        // matching and the viewer falls back to its white base background.
        document.querySelectorAll('.ai-modal-overlay').forEach(function (overlay) {
            overlay.classList.toggle('ai-light-theme', light);
            overlay.classList.toggle('ai-dark-theme', !light);
        });
    }

    function View(view, params) {
        BaseView.apply(this, arguments);
        applyThemeClass(view);
        if (window.MutationObserver) {
            view._aiThemeObserver = new MutationObserver(function () { applyThemeClass(view); });
            view._aiThemeObserver.observe(document.documentElement, { attributes: true, attributeFilter: ['class', 'data-theme'] });
            view._aiThemeObserver.observe(document.body, { attributes: true, attributeFilter: ['class', 'data-theme'] });
        }

        Array.prototype.forEach.call(view.querySelectorAll('.ai-tab-btn'), function (btn) {
            btn.addEventListener('click', function () {
                view._aiTabInited = false;
                switchTab(view, btn.getAttribute('data-tab'));
            });
        });

        view.querySelector('#btnSearch').addEventListener('click', function () {
            loadItems(view);
        });
        view.querySelector('#txtSearch').addEventListener('keydown', function (e) {
            if (e.key === 'Enter' || e.keyCode === 13) loadItems(view);
        });

        view.querySelector('#itemsContainer').addEventListener('click', function (e) {
            var toggle = e.target.closest ? e.target.closest('.ai-series-toggle') : null;
            if (toggle) {
                var idx = parseInt(toggle.getAttribute('data-series-idx'), 10);
                var key = (view._aiSeriesKeys || [])[idx];
                if (key) {
                    view._aiExpandedSeries = view._aiExpandedSeries || {};
                    view._aiExpandedSeries[key] = !view._aiExpandedSeries[key];
                    if (view._aiLastGroups) renderGroups(view, view._aiLastGroups, view._aiLastTargetLanguage);
                }
                return;
            }

            var ignoreSeriesBtn = e.target.closest ? e.target.closest('.ai-ignore-series-btn') : null;
            if (ignoreSeriesBtn) {
                var sIdx = parseInt(ignoreSeriesBtn.getAttribute('data-series-idx'), 10);
                var seriesKey = (view._aiSeriesKeys || [])[sIdx];
                var group = (view._aiLastGroups || [])[sIdx];
                if (!seriesKey || !group || !group.episodes || !group.episodes.length) return;
                var allIgnored = group.episodes.every(function (en) { return !!en.item.IsIgnored; });
                var ignoreSeries = !allIgnored;
                var seriesEl = ignoreSeriesBtn.closest('.ai-series-group');
                ignoreSeriesBtn.disabled = true;
                aiApi('POST', 'AiSubtitle/Ignore', {
                    Key: 'series:' + seriesKey,
                    Ignore: ignoreSeries
                }).then(function (res) {
                    if (res && res.Success) {
                        group.episodes.forEach(function (en) { en.item.IsIgnored = ignoreSeries; });
                        if (ignoreSeries && !view._aiIncludeIgnored) {
                            showToast('已忽略剧集');
                            animateRemove(seriesEl, function () {
                                view._aiLastGroups = (view._aiLastGroups || []).filter(function (g) { return g !== group; });
                                rerenderItemsLocal(view);
                            });
                        } else {
                            showToast(ignoreSeries ? '已忽略剧集' : '已取消忽略');
                            rerenderItemsLocal(view);
                        }
                    } else {
                        ignoreSeriesBtn.disabled = false;
                        showToast('更新忽略清单失败: ' + ((res && res.Error) || '未知错误'), true);
                    }
                }, function (err) {
                    ignoreSeriesBtn.disabled = false;
                    showToast('更新忽略清单失败: ' + (err && err.message ? err.message : err), true);
                });
                return;
            }

            var ignoreBtn = e.target.closest ? e.target.closest('.ai-ignore-btn') : null;
            if (ignoreBtn) {
                var itemId = ignoreBtn.getAttribute('data-item-id');
                var item = view._aiItemMap ? view._aiItemMap[itemId] : null;
                if (!item) return;
                var ignore = !item.IsIgnored;
                var itemEl = ignoreBtn.closest('.ai-list-item');
                ignoreBtn.disabled = true;
                aiApi('POST', 'AiSubtitle/Ignore', {
                    Key: 'item:' + itemId,
                    Ignore: ignore
                }).then(function (res) {
                    if (res && res.Success) {
                        item.IsIgnored = ignore;
                        if (ignore && !view._aiIncludeIgnored) {
                            showToast('已忽略');
                            animateRemove(itemEl, function () {
                                removeLocalItem(view, itemId);
                            });
                        } else {
                            showToast(ignore ? '已忽略' : '已取消忽略');
                            rerenderItemsLocal(view);
                        }
                    } else {
                        ignoreBtn.disabled = false;
                        showToast('更新忽略清单失败: ' + ((res && res.Error) || '未知错误'), true);
                    }
                }, function (err) {
                    ignoreBtn.disabled = false;
                    showToast('更新忽略清单失败: ' + (err && err.message ? err.message : err), true);
                });
                return;
            }

            var btn = e.target.closest ? e.target.closest('.ai-translate-btn') : null;
            if (!btn || btn.disabled) return;
            submitTranslate(view, btn);
        });

        view.querySelector('#chkNoIgnored').addEventListener('change', function () {
            loadItems(view);
        });

        view.querySelector('#btnRefreshJobs').addEventListener('click', function () {
            loadJobs(view);
        });

        view.querySelector('#btnJobsPrev').addEventListener('click', function () {
            var page = view._aiJobsPage || 1;
            if (page <= 1) return;
            view._aiJobsPage = page - 1;
            loadJobs(view);
        });
        view.querySelector('#btnCleanJobs').addEventListener('click', function () { document.getElementById('cleanJobsModal').hidden = false; });
        view.querySelector('#btnCleanClose').addEventListener('click', function () { document.getElementById('cleanJobsModal').hidden = true; });
        view.querySelector('#btnCleanConfirm').addEventListener('click', function () {
            var modal = document.getElementById('cleanJobsModal');
            var btn = view.querySelector('#btnCleanConfirm'); btn.disabled = true;
            var statuses = Array.prototype.map.call(modal.querySelectorAll('.cleanJobsStatus:checked'), function (x) { return x.value; });
            Promise.all(statuses.map(function (status) { return aiApi('POST', 'AiSubtitle/CleanJobs', { Status: status }); })).then(function (results) { modal.hidden = true; btn.disabled = false; showToast('已清理 ' + results.reduce(function (n, x) { return n + (x.Count || 0); }, 0) + ' 条任务'); loadJobs(view); }, function () { btn.disabled = false; });
        });

        view.querySelector('#btnJobsNext').addEventListener('click', function () {
            view._aiJobsPage = (view._aiJobsPage || 1) + 1;
            loadJobs(view);
        });

        view.querySelector('#jobsContainer').addEventListener('click', function (e) {
            var logBtn = e.target.closest ? e.target.closest('.ai-log-btn') : null;
            if (logBtn) {
                var logJobId = logBtn.getAttribute('data-job-id');
                view._aiOpenJobLogs = view._aiOpenJobLogs || {};
                view._aiOpenJobLogs[logJobId] = !view._aiOpenJobLogs[logJobId];
                loadJobs(view);
                return;
            }

            var viewBtn = e.target.closest ? e.target.closest('.ai-view-btn') : null;
            if (viewBtn) {
                openCompareModal(view, viewBtn.getAttribute('data-job-id'));
                return;
            }

            var resumeBtn = e.target.closest ? e.target.closest('.ai-resume-btn') : null;
            if (resumeBtn) { resumeBtn.disabled = true; aiApi('POST', 'AiSubtitle/Resume', { JobId: resumeBtn.getAttribute('data-job-id') }).then(function () { loadJobs(view); }, function () { resumeBtn.disabled = false; }); return; }

            var deleteBtn = e.target.closest ? e.target.closest('.ai-delete-btn') : null;
            if (deleteBtn) {
                if (deleteBtn.disabled) return;
                openDeleteModal(view, deleteBtn.getAttribute('data-job-id'));
                return;
            }

            var btn = e.target.closest ? e.target.closest('.ai-cancel-btn') : null;
            if (!btn) return;
            var jobId = btn.getAttribute('data-job-id');
            btn.disabled = true;
            aiApi('POST', 'AiSubtitle/Cancel', { JobId: jobId }).then(function () {
                loadJobs(view);
            }, function () {
                btn.disabled = false;
            });
        });

        var deleteModal = view.querySelector('#deleteModal');
        var compareModal = view.querySelector('#compareModal');
        var configModal = view.querySelector('#configModal');
        var restartModal = view.querySelector('#restartModal');
        if (deleteModal && compareModal && configModal && restartModal) {
            var oldDelete = document.getElementById('deleteModal');
            if (oldDelete && oldDelete !== deleteModal) oldDelete.remove();
            var oldCompare = document.getElementById('compareModal');
            if (oldCompare && oldCompare !== compareModal) oldCompare.remove();
            var oldConfig = document.getElementById('configModal');
            if (oldConfig && oldConfig !== configModal) oldConfig.remove();
            var oldRestart = document.getElementById('restartModal');
            if (oldRestart && oldRestart !== restartModal) oldRestart.remove();
            document.body.appendChild(deleteModal);
            document.body.appendChild(compareModal);
            document.body.appendChild(configModal);
            document.body.appendChild(restartModal);
            // The modals leave the view subtree, so copy the resolved theme
            // class after moving them to document.body.
            applyThemeClass(view);
            view._aiDeleteModal = deleteModal;
            view._aiCompareModal = compareModal;
            view._aiConfigModal = configModal;
            view._aiRestartModal = restartModal;
        }

        if (restartModal) {
            restartModal.querySelector('#btnRestartOk').addEventListener('click', function () {
                restartModal.hidden = true;
            });
            restartModal.addEventListener('click', function (e) {
                if (e.target === restartModal) restartModal.hidden = true;
            });
        }

        if (configModal) {
            configModal.querySelector('#btnConfigCancel').addEventListener('click', function () {
                configModal.hidden = true;
            });
            configModal.querySelector('#btnConfigGo').addEventListener('click', function () {
                configModal.hidden = true;
                view._aiTabInited = false;
                switchTab(view, 'settings');
            });
            configModal.addEventListener('click', function (e) {
                if (e.target === configModal) configModal.hidden = true;
            });
        }

        deleteModal.querySelector('#btnDeleteCancel').addEventListener('click', function () {
            deleteModal.hidden = true;
        });
        deleteModal.addEventListener('click', function (e) {
            if (e.target === deleteModal) deleteModal.hidden = true;
        });
        deleteModal.querySelector('#btnDeleteConfirm').addEventListener('click', function () {
            var jobId = view._aiDeleteJobId;
            if (!jobId) return;
            var checkbox = deleteModal.querySelector('#chkDeleteSubtitle');
            var deleteSubtitle = !deleteModal.querySelector('#deleteSubtitleWrap').hidden && checkbox.checked;
            aiApi('POST', 'AiSubtitle/DeleteJob', { JobId: jobId, DeleteSubtitle: deleteSubtitle }).then(function (res) {
                if (res && res.Success) {
                    deleteModal.hidden = true;
                    view._aiDeleteJobId = null;
                    loadJobs(view);
                } else {
                    deleteModal.querySelector('#deleteModalText').textContent = '删除失败：' + ((res && res.Error) || '未知错误');
                }
            }, function (err) {
                deleteModal.querySelector('#deleteModalText').textContent = '删除失败：' + (err && err.message ? err.message : err);
            });
        });

        compareModal.querySelector('#btnCompareClose').addEventListener('click', function () {
            compareModal.hidden = true;
        });
        compareModal.querySelector('#btnCompareMore').addEventListener('click', function () {
            var state = view._aiCompareState;
            if (!state || state.busy) return;
            var moreBtn = compareModal.querySelector('#btnCompareMore');
            moreBtn.disabled = true;
            setButtonLabel(moreBtn, '正在加载...');
            loadComparePage(view, state.jobId, state.startIndex, false);
        });
        compareModal.addEventListener('click', function (e) {
            if (e.target === compareModal) compareModal.hidden = true;
        });
        document.addEventListener('keydown', function (e) {
            if (e.key === 'Escape' || e.keyCode === 27) {
                if (compareModal && !compareModal.hidden) compareModal.hidden = true;
                if (deleteModal && !deleteModal.hidden) deleteModal.hidden = true;
                if (configModal && !configModal.hidden) configModal.hidden = true;
                if (restartModal && !restartModal.hidden) restartModal.hidden = true;
            }
        });
        view.querySelector('#btnCheckUpdate').addEventListener('click', function () {
            checkUpdate(view, false);
        });

        view.querySelector('#btnUpdateNow').addEventListener('click', function () {
            selfUpdate(view);
        });

        ['chkAutoTranslateMissing', 'chkAutoTranslateOnPlayback'].forEach(function (id) {
            var toggle = view.querySelector('#' + id);
            if (!toggle) return;
            toggle.addEventListener('change', function () {
                if (!toggle.checked) return;
                var endpoint = val(view, '#txtEndpoint').trim();
                var model = getSelectedModel(view).trim();
                if (!endpoint || !model) {
                    toggle.checked = false;
                    setTestResult(view, false, '启用自动翻译前请先配置服务端点和模型。');
                    showToast('启用自动翻译前请先配置服务端点和模型', true);
                }
            });
        });

        view.querySelector('#btnTest').addEventListener('click', function () {
            setTestResult(view, true, '正在测试连接...');
            aiApi('POST', 'AiSubtitle/Test', {
                Endpoint: val(view, '#txtEndpoint'),
                ApiKey: val(view, '#txtApiKey'),
                Model: getSelectedModel(view)
            }).then(function (res) {
                if (res && res.Success) setTestResult(view, true, res.Message || '连接成功');
                else setTestResult(view, false, (res && res.Error) || '连接失败');
            }, function (err) {
                setTestResult(view, false, '连接失败: ' + (err && err.message ? err.message : err));
            });
        });

        view.querySelector('#settingsForm').addEventListener('submit', function (e) {
            e.preventDefault();
            submitSettings(view);
            return false;
        });

        view.querySelector('#btnRefreshModels').addEventListener('click', function () {
            view._aiModelsKey = null;
            loadModels(view, true);
        });

        view.querySelector('#txtEndpoint').addEventListener('change', function () {
            view._aiModelsKey = null;
            scheduleModelRefresh(view);
        });

        view.querySelector('#txtApiKey').addEventListener('change', function () {
            view._aiModelsKey = null;
            scheduleModelRefresh(view);
        });
    }

    Object.assign(View.prototype, BaseView.prototype);

    View.prototype.onResume = function () {
        BaseView.prototype.onResume.apply(this, arguments);
        var view = this.view;
        stopPolling(view);
        view._aiItemsLoaded = false;
        view._aiTabInited = false;
        setListStatus(view, '', false);

        loading.show();
        return ApiClient.getPluginConfiguration(pluginUniqueId).then(function (config) {
            view._aiConfig = config;
            fillForm(view, config);
            setSelectValue(view.querySelector('#selTargetLanguage'), config.TargetLanguage || 'zh-CN', 'zh-CN');
            loading.hide();
            switchTab(view, view._aiActiveTab || 'manage');
            return updateJobCount(view);
        }, function () {
            setSelectValue(view.querySelector('#selTargetLanguage'), 'zh-CN', 'zh-CN');
            loading.hide();
            switchTab(view, view._aiActiveTab || 'manage');
            return updateJobCount(view);
        });
    };

    View.prototype.onPause = function () {
        stopPolling(this.view);
        if (this.view._aiDeleteModal) this.view._aiDeleteModal.hidden = true;
        if (this.view._aiCompareModal) this.view._aiCompareModal.hidden = true;
        if (this.view._aiConfigModal) this.view._aiConfigModal.hidden = true;
        if (this.view._aiRestartModal) this.view._aiRestartModal.hidden = true;
        if (BaseView.prototype.onPause) {
            BaseView.prototype.onPause.apply(this, arguments);
        }
    };

    return View;
});
