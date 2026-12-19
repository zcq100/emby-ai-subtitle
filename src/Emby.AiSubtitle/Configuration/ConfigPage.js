define(['baseView', 'loading', 'emby-input', 'emby-button', 'emby-toggle', 'emby-scroller'], function (BaseView, loading) {
    'use strict';

    var pluginUniqueId = 'b3a6e2c1-7d4f-4a8b-9c5e-1f2a3b4c5d6e';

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

    function setTestResult(view, ok, text) {
        var el = view.querySelector('#testResult');
        if (!el) return;
        el.style.color = ok ? '#2e7d32' : '#c62828';
        el.textContent = text || '';
    }

    function val(view, selector) {
        var el = view.querySelector(selector);
        return el ? el.value : '';
    }

    function intVal(view, selector, def) {
        var v = parseInt(val(view, selector), 10);
        return isNaN(v) ? def : v;
    }

    function fillForm(view, config) {
        view.querySelector('#txtEndpoint').value = config.Endpoint || '';
        view.querySelector('#txtApiKey').value = config.ApiKey || '';
        view.querySelector('#txtModel').value = config.Model || '';
        view.querySelector('#txtTargetLanguage').value = config.TargetLanguage || 'zh-CN';
        view.querySelector('#txtExtraPrompt').value = config.ExtraPrompt || '';
        view.querySelector('#txtBatchSize').value = config.BatchSize || 40;
        view.querySelector('#txtMaxCharsPerRequest').value = config.MaxCharsPerRequest || 6000;
        view.querySelector('#txtTimeoutSeconds').value = config.TimeoutSeconds || 120;
        view.querySelector('#chkAutoTranslateMissing').checked = !!config.AutoTranslateMissing;
        view.querySelector('#txtAutoTranslateMaxItems').value = config.AutoTranslateMaxItems || 3;
    }

    function loadConfig(view) {
        loading.show();
        return ApiClient.getPluginConfiguration(pluginUniqueId).then(function (config) {
            fillForm(view, config);
            setTestResult(view, true, '');
            loading.hide();
        }, function (err) {
            loading.hide();
            setTestResult(view, false, '读取配置失败: ' + (err && err.message ? err.message : err));
        });
    }

    function View(view, params) {
        BaseView.apply(this, arguments);

        view.querySelector('#btnTest').addEventListener('click', function () {
            setTestResult(view, true, '正在测试连接...');
            aiApi('POST', '/emby/AiSubtitle/Test', {
                Endpoint: val(view, '#txtEndpoint'),
                ApiKey: val(view, '#txtApiKey'),
                Model: val(view, '#txtModel')
            }).then(function (res) {
                if (res && res.Success) setTestResult(view, true, res.Message || '连接成功');
                else setTestResult(view, false, (res && res.Error) || '连接失败');
            }, function (err) {
                setTestResult(view, false, '连接失败: ' + (err && err.message ? err.message : err));
            });
        });

        view.querySelector('form').addEventListener('submit', function (e) {
            e.preventDefault();
            loading.show();
            ApiClient.getPluginConfiguration(pluginUniqueId).then(function (config) {
                config.Endpoint = val(view, '#txtEndpoint').trim();
                config.ApiKey = val(view, '#txtApiKey');
                config.Model = val(view, '#txtModel').trim();
                config.TargetLanguage = val(view, '#txtTargetLanguage').trim() || 'zh-CN';
                config.ExtraPrompt = val(view, '#txtExtraPrompt');
                config.BatchSize = intVal(view, '#txtBatchSize', 40);
                config.MaxCharsPerRequest = intVal(view, '#txtMaxCharsPerRequest', 6000);
                config.TimeoutSeconds = intVal(view, '#txtTimeoutSeconds', 120);
                config.AutoTranslateMissing = view.querySelector('#chkAutoTranslateMissing').checked;
                config.AutoTranslateMaxItems = intVal(view, '#txtAutoTranslateMaxItems', 3);
                return ApiClient.updatePluginConfiguration(pluginUniqueId, config).then(function (result) {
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
            return false;
        });
    }

    Object.assign(View.prototype, BaseView.prototype);

    View.prototype.onResume = function () {
        BaseView.prototype.onResume.apply(this, arguments);
        return loadConfig(this.view);
    };

    return View;
});
