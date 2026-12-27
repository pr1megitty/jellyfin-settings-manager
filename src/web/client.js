// Settings Manager: applies the admin's rules to the settings Jellyfin keeps in this browser.
(function () {
    'use strict';
    var PRE = 'settingsmanager-', LOOK = 'localplayersubtitleappearance3';
    var ls = window.localStorage, user = null, busy = false, asked = 0;

    function read(key) { try { return JSON.parse(ls.getItem(key)) || {}; } catch (e) { return {}; } }
    function put(key, value) {
        if (value === null || value === undefined) { ls.removeItem(key); } else if (ls.getItem(key) !== value) { ls.setItem(key, value); }
    }

    // Each kind of setting the way jellyfin-web stores it.
    var stores = {
        device: { get: function (k) { return ls.getItem(k); }, set: put },
        userDevice: { get: function (k, u) { return ls.getItem(u + '-' + k); }, set: function (k, v, u) { put(u + '-' + k, v); } },
        // "Auto" is a switch of its own next to the chosen speed. Key: Video-true is video on the home network.
        quality: {
            get: function (k) { var auto = ls.getItem('enableautobitratebitrate-' + k); return auto === null ? null : auto === 'false' ? ls.getItem('maxbitrate-' + k) : ''; },
            set: function (k, v) {
                put('enableautobitratebitrate-' + k, v === null ? null : v === '' ? 'true' : 'false');
                put('maxbitrate-' + k, v || null); // on Auto, Jellyfin measures it again
            }
        },
        look: {
            get: function (k, u) { var v = read(u + '-' + LOOK)[k]; return v === undefined ? null : String(v); },
            set: function (k, v, u) { var all = read(u + '-' + LOOK); if (v === null) { delete all[k]; } else { all[k] = v; } put(u + '-' + LOOK, JSON.stringify(all)); }
        }
    };

    // Same rules as Decide in Rules.cs.
    function decide(rule, current, mark) {
        if (!rule) { return { value: mark && current === mark.applied ? mark.before : current, mark: null }; }
        if (!mark) { return { value: rule.value, mark: { before: current, applied: rule.value } }; }
        var set = rule.locked || (mark.applied !== rule.value && current === mark.applied);
        return { value: set ? rule.value : current, mark: { before: mark.before, applied: rule.value } };
    }

    function apply(u) {
        var rules = read(PRE + 'rules-' + u);
        // Device settings are shared by every account on this device, so what was there before is too.
        [[PRE + 'before', true], [PRE + 'before-' + u, false]].forEach(function (part) {
            var marks = read(part[0]), ids = Object.keys(marks);
            Object.keys(rules).forEach(function (id) { if (ids.indexOf(id) < 0) { ids.push(id); } });
            ids.forEach(function (id) {
                var kind = id.slice(0, id.indexOf(':')), key = id.slice(id.indexOf(':') + 1), store = stores[kind];
                if (!store || (kind === 'device' || kind === 'quality') !== part[1]) { return; }
                var current = store.get(key, u), next = decide(rules[id], current, marks[id]);
                if (next.mark) { marks[id] = next.mark; } else { delete marks[id]; }
                put(part[0], JSON.stringify(marks));
                if (next.value !== current) { store.set(key, next.value, u); }
            });
        });
    }

    function safely(u) { try { apply(u); } catch (e) { console.error('[Settings Manager]', e); } }

    function ask(u) {
        if (busy) { return; }
        busy = true;
        asked = Date.now();
        window.ApiClient.getJSON(window.ApiClient.getUrl('SettingsManager/Mine')).then(function (rules) {
            busy = false;
            put(PRE + 'rules-' + u, JSON.stringify(rules));
            put(PRE + 'user', u);
            user = u;
            safely(u);
        }, function () { busy = false; });
    }

    function tick() {
        var api = window.ApiClient, u = api && api.getCurrentUserId && api.accessToken && api.accessToken() && api.getCurrentUserId();
        if (!u) { return; }
        if (u !== user && Date.now() - asked > 5000) { ask(u); }
        if (u === user) { safely(u); }
    }

    // Before Jellyfin starts: what this user's rules were last time.
    var last = ls.getItem(PRE + 'user');
    if (last) { safely(last); }
    setInterval(tick, 1000);
    window.addEventListener('hashchange', function (e) {
        // Settings saved with the account are put back by the server when a settings page is left.
        if (user && /mypreferences/.test(e.oldURL || '')) { ask(user); }
    });
    document.addEventListener('visibilitychange', function () {
        if (!document.hidden && user && Date.now() - asked > 600000) { ask(user); }
    });
})();
