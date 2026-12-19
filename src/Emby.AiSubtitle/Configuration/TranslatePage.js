define(['baseView', 'loading', 'emby-input', 'emby-button', 'emby-toggle', 'emby-scroller'], function (BaseView, loading) {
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
                url = ApiClient.getUrl(path);
            } catch (e) {
                url = path;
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

    function setListStatus(view, text, isError) {
        var el = view.querySelector('#listStatus');
        if (!el) return;
        el.style.color = isError ? '#c62828' : '';
        el.textContent = text || '';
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

    function renderItems(view, data) {
        var container = view.querySelector('#itemsContainer');
        var items = data.Items || [];
        if (!items.length) {
            container.innerHTML = '<div class="fieldDescription" style="padding:16px 0;">没有符合条件的媒体。</div>';
            return;
        }

        var html = '';
        items.forEach(function (item) {
            var title = formatTitle(item);
            var badges = '';
            if (item.HasTargetSubtitle) {
                badges += '<span style="display:inline-block;padding:2px 8px;margin:2px 4px 2px 0;border-radius:10px;background:#e8f5e9;color:#2e7d32;font-size:12px;">已有目标语言字幕</span>';
            }
            if (item.HasAiSubtitle) {
                badges += '<span style="display:inline-block;padding:2px 8px;margin:2px 4px 2px 0;border-radius:10px;background:#e3f2fd;color:#1565c0;font-size:12px;">已有 AI 翻译</span>';
            }
            (item.Subtitles || []).forEach(function (s) {
                var color = s.IsText ? (s.MatchesTarget ? '#2e7d32' : '#555') : '#b26a00';
                var bg = s.IsText ? (s.MatchesTarget ? '#e8f5e9' : '#f0f0f0') : '#fff3e0';
                var label = (s.DisplayLanguage || s.Language || '未知') +
                    ' · ' + (s.Codec || '?') +
                    ' · ' + (s.IsExternal ? '外挂' : '内嵌') +
                    (s.IsText ? '' : ' · 图形');
                badges += '<span style="display:inline-block;padding:2px 8px;margin:2px 4px 2px 0;border-radius:10px;background:' + bg + ';color:' + color + ';font-size:12px;">' + esc(label) + '</span>';
            });
            if (!(item.Subtitles || []).length) {
                badges += '<span style="display:inline-block;padding:2px 8px;margin:2px 4px 2px 0;border-radius:10px;background:#ffebee;color:#c62828;font-size:12px;">无字幕流</span>';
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
            html += '<div class="listItem listItem-border" data-item-id="' + esc(item.Id) + '" style="display:block;padding:12px;">' +
                '<div style="display:flex;gap:12px;align-items:flex-start;justify-content:space-between;flex-wrap:wrap;">' +
                '<div style="min-width:200px;flex:1;">' +
                '<div style="font-weight:600;word-break:break-all;">' + esc(title) + '</div>' +
                '<div class="fieldDescription" style="word-break:break-all;">' + esc(item.Path || '') + '</div>' +
                '<div style="margin-top:6px;">' + badges + '</div>' +
                '</div>' +
                '<div style="white-space:nowrap;display:flex;gap:8px;align-items:center;flex-wrap:wrap;justify-content:flex-end;">' +
                '<select class="ai-source-select emby-select emby-select-withcolor" style="min-width:160px;max-width:280px;"' + (disabled ? ' disabled="disabled"' : '') + '>' + options + '</select>' +
                '<button type="button" class="raised button-submit emby-button ai-translate-btn"' + (disabled ? ' disabled="disabled"' : '') + '>' + (disabled ? '无文本字幕' : 'AI 翻译') + '</button>' +
                '</div>' +
                '</div>' +
                '</div>';
        });

        container.innerHTML = html;
    }

    function loadItems(view) {
        var targetLanguage = view.querySelector('#txtTargetLanguage').value.trim();
        var search = view.querySelector('#txtSearch').value.trim();
        var onlyMissing = view.querySelector('#chkOnlyMissing').checked;
        var url = '/emby/AiSubtitle/Items?Limit=50&StartIndex=0' +
            '&TargetLanguage=' + encodeURIComponent(targetLanguage) +
            '&Search=' + encodeURIComponent(search) +
            '&OnlyMissing=' + (onlyMissing ? 'true' : 'false');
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

    function renderJobs(view, data) {
        var container = view.querySelector('#jobsContainer');
        var jobs = (data && data.Jobs) || [];
        if (!jobs.length) {
            container.innerHTML = '<div class="fieldDescription" style="padding:8px 0;">暂无翻译任务。</div>';
            return;
        }

        var html = '<div style="overflow-x:auto;"><table style="width:100%;border-collapse:collapse;font-size:13px;">' +
            '<thead><tr>' +
            '<th style="text-align:left;padding:6px;">媒体</th>' +
            '<th style="text-align:left;padding:6px;">目标语言</th>' +
            '<th style="text-align:left;padding:6px;">状态</th>' +
            '<th style="text-align:left;padding:6px;">进度</th>' +
            '<th style="text-align:left;padding:6px;min-width:200px;">结果 / 说明</th>' +
            '<th style="text-align:left;padding:6px;"></th>' +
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
                ? '<button type="button" class="ai-cancel-btn emby-button" data-job-id="' + esc(job.Id) + '" style="padding:2px 8px;">取消</button>'
                : '';
            html += '<tr style="border-top:1px solid rgba(128,128,128,0.2);">' +
                '<td style="padding:6px;word-break:break-all;">' + esc(name || '') + '</td>' +
                '<td style="padding:6px;">' + esc(job.TargetLanguage || '') + '</td>' +
                '<td style="padding:6px;">' + esc(status) + '</td>' +
                '<td style="padding:6px;"><progress max="100" value="' + percent + '" style="width:80px;vertical-align:middle;"></progress> ' + percent + '%</td>' +
                '<td style="padding:6px;word-break:break-all;">' + esc(detail) + '</td>' +
                '<td style="padding:6px;">' + cancelBtn + '</td>' +
                '</tr>';
        });
        html += '</tbody></table></div>';
        container.innerHTML = html;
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
        }, 2000);
    }

    function loadJobs(view) {
        return aiApi('GET', '/emby/AiSubtitle/Jobs').then(function (data) {
            if (!data || !data.Success) {
                view.querySelector('#jobsContainer').innerHTML = '<div class="fieldDescription">读取任务失败: ' + esc((data && data.Error) || '') + '</div>';
                return;
            }
            renderJobs(view, data);
            var hasActive = (data.Jobs || []).some(function (j) {
                return j.Status === 'queued' || j.Status === 'running';
            });
            if (hasActive) startPolling(view);
            else stopPolling(view);
        }, function (err) {
            view.querySelector('#jobsContainer').innerHTML = '<div class="fieldDescription">读取任务失败: ' + esc(err && err.message ? err.message : err) + '</div>';
        });
    }

    function View(view, params) {
        BaseView.apply(this, arguments);

        view.querySelector('#btnSearch').addEventListener('click', function () {
            loadItems(view);
        });
        view.querySelector('#btnRefreshJobs').addEventListener('click', function () {
            loadJobs(view);
        });
        view.querySelector('#txtSearch').addEventListener('keydown', function (e) {
            if (e.key === 'Enter' || e.keyCode === 13) loadItems(view);
        });

        view.querySelector('#itemsContainer').addEventListener('click', function (e) {
            var btn = e.target.closest ? e.target.closest('.ai-translate-btn') : null;
            if (!btn || btn.disabled) return;
            var row = btn.closest('[data-item-id]');
            if (!row) return;
            var itemId = row.getAttribute('data-item-id');
            var select = row.querySelector('.ai-source-select');
            var sourceIndex = null;
            if (select && select.value !== '') {
                sourceIndex = parseInt(select.value, 10);
                if (isNaN(sourceIndex)) sourceIndex = null;
            }
            var targetLanguage = view.querySelector('#txtTargetLanguage').value.trim();
            btn.disabled = true;
            btn.textContent = '提交中...';
            aiApi('POST', '/emby/AiSubtitle/Translate', {
                ItemId: itemId,
                TargetLanguage: targetLanguage || null,
                SourceStreamIndex: sourceIndex
            }).then(function (res) {
                if (res && res.Success) {
                    setListStatus(view, '已创建翻译任务。', false);
                    loadJobs(view);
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
        });

        view.querySelector('#jobsContainer').addEventListener('click', function (e) {
            var btn = e.target.closest ? e.target.closest('.ai-cancel-btn') : null;
            if (!btn) return;
            var jobId = btn.getAttribute('data-job-id');
            btn.disabled = true;
            aiApi('POST', '/emby/AiSubtitle/Cancel', { JobId: jobId }).then(function () {
                loadJobs(view);
            }, function () {
                btn.disabled = false;
            });
        });
    }

    Object.assign(View.prototype, BaseView.prototype);

    View.prototype.onResume = function () {
        BaseView.prototype.onResume.apply(this, arguments);
        var view = this.view;
        stopPolling(view);
        setListStatus(view, '', false);
        view.querySelector('#itemsContainer').innerHTML = '';
        loading.show();
        return ApiClient.getPluginConfiguration(pluginUniqueId).then(function (config) {
            var input = view.querySelector('#txtTargetLanguage');
            if (!input.value) input.value = config.TargetLanguage || 'zh-CN';
            loading.hide();
            loadItems(view);
            return loadJobs(view);
        }, function () {
            var input = view.querySelector('#txtTargetLanguage');
            if (!input.value) input.value = 'zh-CN';
            loading.hide();
            loadItems(view);
            return loadJobs(view);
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
