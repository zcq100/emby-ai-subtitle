define(['baseView', 'loading', 'emby-input', 'emby-button', 'emby-toggle', 'emby-select', 'emby-textarea', 'emby-scroller'], function (BaseView, loading) {
    'use strict';

    var pluginUniqueId = 'b3a6e2c1-7d4f-4a8b-9c5e-1f2a3b4c5d6e';
    var statusNames = {
        queued: '排队中',
        running: '翻译中',
        completed: '已完成',
        failed: '失败',
        cancelled: '已取消'
    };

    function esc(value) {
        return String(value === null || value === undefined ? '' : value)
            .replace(/&/g, '&amp;')
            .replace(/</g, '&lt;')
            .replace(/>/g, '&gt;')
            .replace(/"/g, '&quot;')
            .replace(/'/g, '&#39;');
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
            b.classList.toggle('active', b.getAttribute('data-tab') === name);
        });
        Array.prototype.forEach.call(view.querySelectorAll('.ai-tab-panel'), function (p) {
            p.hidden = p.getAttribute('data-tab-panel') !== name;
        });
        if (name === 'manage') {
            if (!view._aiItemsLoaded) loadItems(view);
        } else if (name === 'jobs') {
            loadJobs(view);
        } else if (name === 'settings') {
            loadConfig(view);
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
        view.querySelector('#txtDefaultTargetLanguage').value = config.TargetLanguage || 'zh-CN';
        view.querySelector('#txtExtraPrompt').value = config.ExtraPrompt || '';
        view.querySelector('#txtBatchSize').value = config.BatchSize || 40;
        view.querySelector('#txtMaxCharsPerRequest').value = config.MaxCharsPerRequest || 6000;
        view.querySelector('#txtTimeoutSeconds').value = config.TimeoutSeconds || 120;
        view.querySelector('#chkAutoTranslateMissing').checked = !!config.AutoTranslateMissing;
        view.querySelector('#txtAutoTranslateMaxItems').value = config.AutoTranslateMaxItems || 3;
        var manageLang = view.querySelector('#txtTargetLanguage');
        if (manageLang && !manageLang.value) manageLang.value = config.TargetLanguage || 'zh-CN';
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
            config.TargetLanguage = val(view, '#txtDefaultTargetLanguage').trim() || 'zh-CN';
            config.ExtraPrompt = val(view, '#txtExtraPrompt');
            config.BatchSize = intVal(view, '#txtBatchSize', 40);
            config.MaxCharsPerRequest = intVal(view, '#txtMaxCharsPerRequest', 6000);
            config.TimeoutSeconds = intVal(view, '#txtTimeoutSeconds', 120);
            config.AutoTranslateMissing = view.querySelector('#chkAutoTranslateMissing').checked;
            config.AutoTranslateMaxItems = intVal(view, '#txtAutoTranslateMaxItems', 3);
            return ApiClient.updatePluginConfiguration(pluginUniqueId, config).then(function (result) {
                view._aiSavedModel = config.Model;
                var manageLang = view.querySelector('#txtTargetLanguage');
                if (manageLang) manageLang.value = config.TargetLanguage;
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

    function renderItems(view, data) {
        var container = view.querySelector('#itemsContainer');
        var items = data.Items || [];
        if (!items.length) {
            container.innerHTML = '<div class="ai-card ai-empty">没有找到符合条件的影片/剧集。<br/>可以尝试取消勾选“仅显示缺少目标语言字幕”或清空搜索词后再查询。</div>';
            return;
        }

        var html = '';
        items.forEach(function (item) {
            var title = formatTitle(item);
            var badges = '';
            if (item.HasTargetSubtitle) {
                badges += '<span class="ai-badge ai-badge-ok">已有目标语言字幕</span>';
            }
            if (item.HasAiSubtitle) {
                badges += '<span class="ai-badge ai-badge-ai">已有 AI 翻译</span>';
            }
            (item.Subtitles || []).forEach(function (s) {
                var cls = 'ai-badge';
                if (!s.IsText) cls += ' ai-badge-warn';
                else if (s.MatchesTarget) cls += ' ai-badge-ok';
                var label = (s.DisplayLanguage || s.Language || '未知') +
                    ' · ' + (s.Codec || '?') +
                    ' · ' + (s.IsExternal ? '外挂' : '内嵌') +
                    (s.IsText ? '' : ' · 图形');
                badges += '<span class="' + cls + '">' + esc(label) + '</span>';
            });
            if (!(item.Subtitles || []).length) {
                badges += '<span class="ai-badge ai-badge-err">无字幕流</span>';
            }

            var options = '<option value="">自动选择</option>';
            (item.Subtitles || []).forEach(function (s) {
                if (!s.IsText) return;
                var label2 = (s.DisplayLanguage || s.Language || '未知') +
                    ' · ' + (s.Codec || '?') +
                    ' · ' + (s.IsExternal ? '外挂' : '内嵌') +
                    (s.Title ? ' · ' + s.Title : '');
                options += '<option value="' + s.Index + '">' + esc(label2) + '</option>';
            });

            var disabled = !item.CanTranslate;
            html += '<div class="ai-list-item" data-item-id="' + esc(item.Id) + '">' +
                '<div class="ai-item-main">' +
                '<div class="ai-item-title">' + esc(title) + '</div>' +
                '<div class="ai-item-path">' + esc(item.Path || '') + '</div>' +
                '<div class="ai-badges">' + badges + '</div>' +
                '</div>' +
                '<div class="ai-item-actions">' +
                '<select class="ai-select emby-select emby-select-withcolor ai-source-select"' + (disabled ? ' disabled="disabled"' : '') + '>' + options + '</select>' +
                '<button type="button" class="raised button-submit emby-button ai-translate-btn"' + (disabled ? ' disabled="disabled"' : '') + '>' + (disabled ? '无文本字幕' : 'AI 翻译') + '</button>' +
                '</div>' +
                '</div>';
        });

        container.innerHTML = html;
    }

    function loadItems(view) {
        var targetLanguage = val(view, '#txtTargetLanguage').trim();
        var search = val(view, '#txtSearch').trim();
        var onlyMissing = view.querySelector('#chkOnlyMissing').checked;
        var url = 'AiSubtitle/Items?Limit=50&StartIndex=0' +
            '&TargetLanguage=' + encodeURIComponent(targetLanguage) +
            '&Search=' + encodeURIComponent(search) +
            '&OnlyMissing=' + (onlyMissing ? 'true' : 'false');
        view._aiItemsLoaded = true;
        setListStatus(view, '正在查询媒体库...', false);
        view.querySelector('#itemsContainer').innerHTML = '';
        loading.show();
        return aiApi('GET', url).then(function (data) {
            loading.hide();
            if (!data || !data.Success) {
                setListStatus(view, '查询失败: ' + ((data && data.Error) || '未知错误'), true);
                return;
            }
            renderItems(view, data);
            var count = (data.Items || []).length;
            if (!data.Exhausted && count >= 50) {
                setListStatus(view, '显示前 ' + count + ' 条结果，可使用搜索缩小范围。', false);
            } else {
                setListStatus(view, '共 ' + (data.TotalCount || count) + ' 条。', false);
            }
        }, function (err) {
            loading.hide();
            setListStatus(view, '查询失败: ' + (err && err.message ? err.message : err), true);
        });
    }

    function submitTranslate(view, btn) {
        var row = btn.closest('[data-item-id]');
        if (!row) return;
        var itemId = row.getAttribute('data-item-id');
        var select = row.querySelector('.ai-source-select');
        var sourceIndex = null;
        if (select && select.value !== '') {
            sourceIndex = parseInt(select.value, 10);
            if (isNaN(sourceIndex)) sourceIndex = null;
        }
        var targetLanguage = val(view, '#txtTargetLanguage').trim();
        btn.disabled = true;
        btn.textContent = '提交中...';
        aiApi('POST', 'AiSubtitle/Translate', {
            ItemId: itemId,
            TargetLanguage: targetLanguage || null,
            SourceStreamIndex: sourceIndex
        }).then(function (res) {
            if (res && res.Success) {
                setListStatus(view, '已创建翻译任务，可在“翻译任务”标签页查看进度。', false);
                updateJobCount(view);
            } else {
                setListStatus(view, '创建翻译任务失败: ' + ((res && res.Error) || '未知错误'), true);
            }
            btn.disabled = false;
            btn.textContent = 'AI 翻译';
        }, function (err) {
            setListStatus(view, '创建翻译任务失败: ' + (err && err.message ? err.message : err), true);
            btn.disabled = false;
            btn.textContent = 'AI 翻译';
        });
    }

    // ---------- 翻译任务 ----------

    function updateJobCount(view) {
        aiApi('GET', 'AiSubtitle/Jobs').then(function (data) {
            if (!data || !data.Success) return;
            renderJobBadge(view, data.Jobs || []);
            if (view._aiActiveTab === 'jobs') renderJobs(view, data);
            var hasActive = (data.Jobs || []).some(function (j) {
                return j.Status === 'queued' || j.Status === 'running';
            });
            if (hasActive) startPolling(view);
            else stopPolling(view);
        }, function () { });
    }

    function renderJobBadge(view, jobs) {
        var active = jobs.filter(function (j) {
            return j.Status === 'queued' || j.Status === 'running';
        }).length;
        var badge = view.querySelector('#tabJobCount');
        if (badge) badge.textContent = active > 0 ? String(active) : '';
    }

    function renderJobs(view, data) {
        var container = view.querySelector('#jobsContainer');
        var jobs = (data && data.Jobs) || [];
        if (!jobs.length) {
            container.innerHTML = '<div class="ai-empty">暂无翻译任务。在“翻译管理”中选择影片并点击“AI 翻译”即可创建任务。</div>';
            return;
        }

        var html = '<div style="overflow-x:auto;"><table class="ai-jobs-table">' +
            '<thead><tr>' +
            '<th>媒体</th>' +
            '<th>目标语言</th>' +
            '<th>状态</th>' +
            '<th>进度</th>' +
            '<th style="min-width:180px;">结果 / 说明</th>' +
            '<th></th>' +
            '</tr></thead><tbody>';

        jobs.forEach(function (job) {
            var name = job.SeriesName ? (job.SeriesName + ' - ' + job.ItemName) : job.ItemName;
            var percent = 0;
            if (job.TotalCues > 0) {
                percent = Math.min(100, Math.round(job.TranslatedCues * 1000 / job.TotalCues) / 10);
            } else if (job.Status === 'completed') {
                percent = 100;
            }
            var status = statusNames[job.Status] || job.Status || '';
            var detail = '';
            if (job.Status === 'running') {
                detail = (job.TranslatedCues || 0) + ' / ' + (job.TotalCues || 0) + ' 条 (' + percent + '%)';
            } else if (job.Status === 'failed') {
                detail = job.Error || '';
            } else if (job.Status === 'completed') {
                detail = job.OutputPath || '';
            }
            var cancelBtn = (job.Status === 'queued' || job.Status === 'running')
                ? '<button type="button" class="ai-cancel-btn emby-button" data-job-id="' + esc(job.Id) + '" style="padding:2px 10px;">取消</button>'
                : '';
            var logOpen = !!(view._aiOpenJobLogs && view._aiOpenJobLogs[job.Id]);
            var logLabel = job.Status === 'failed'
                ? (logOpen ? '隐藏错误信息' : '查看错误信息')
                : (logOpen ? '隐藏日志' : '查看日志');
            var logBtn = '<button type="button" class="ai-log-btn emby-button" data-job-id="' + esc(job.Id) + '" style="padding:2px 10px;margin-right:6px;">' + logLabel + '</button>';
            html += '<tr>' +
                '<td style="word-break:break-all;">' + esc(name || '') + '</td>' +
                '<td>' + esc(job.TargetLanguage || '') + '</td>' +
                '<td>' + esc(status) + '</td>' +
                '<td><progress class="ai-progress" max="100" value="' + percent + '"></progress> ' + percent + '%</td>' +
                '<td style="word-break:break-all;">' + esc(detail) + '</td>' +
                '<td style="white-space:nowrap;">' + logBtn + cancelBtn + '</td>' +
                '</tr>';
            if (logOpen) {
                var logLines = (job.Log && job.Log.length) ? job.Log.join('\n') : ((job.Error ? job.Error : '') || '暂无日志');
                html += '<tr class="ai-job-log-row"><td colspan="6"><pre class="ai-job-log">' + esc(logLines) + '</pre></td></tr>';
            }
        });
        html += '</tbody></table></div>';
        container.innerHTML = html;
    }

    function loadJobs(view) {
        return aiApi('GET', 'AiSubtitle/Jobs').then(function (data) {
            if (!data || !data.Success) {
                view.querySelector('#jobsContainer').innerHTML = '<div class="ai-empty">读取任务失败: ' + esc((data && data.Error) || '') + '</div>';
                return;
            }
            var jobs = data.Jobs || [];
            renderJobBadge(view, jobs);
            renderJobs(view, data);
            var hasActive = jobs.some(function (j) {
                return j.Status === 'queued' || j.Status === 'running';
            });
            if (hasActive) startPolling(view);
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

    function View(view, params) {
        BaseView.apply(this, arguments);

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
            var btn = e.target.closest ? e.target.closest('.ai-translate-btn') : null;
            if (!btn || btn.disabled) return;
            submitTranslate(view, btn);
        });

        view.querySelector('#btnRefreshJobs').addEventListener('click', function () {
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
            fillForm(view, config);
            if (!val(view, '#txtTargetLanguage')) {
                view.querySelector('#txtTargetLanguage').value = config.TargetLanguage || 'zh-CN';
            }
            loading.hide();
            switchTab(view, view._aiActiveTab || 'manage');
            return updateJobCount(view);
        }, function () {
            if (!val(view, '#txtTargetLanguage')) {
                view.querySelector('#txtTargetLanguage').value = 'zh-CN';
            }
            loading.hide();
            switchTab(view, view._aiActiveTab || 'manage');
            return updateJobCount(view);
        });
    };

    View.prototype.onPause = function () {
        stopPolling(this.view);
        if (BaseView.prototype.onPause) {
            BaseView.prototype.onPause.apply(this, arguments);
        }
    };

    return View;
});
