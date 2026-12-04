// Mapas da aba Localização e do mapa de dispositivos (Leaflet + OpenStreetMap).
window.rmMap = (function () {
    const maps = {};

    function tiles() {
        return L.tileLayer('https://tile.openstreetmap.org/{z}/{x}/{y}.png', {
            maxZoom: 19,
            attribution: '&copy; <a href="https://www.openstreetmap.org/copyright" target="_blank" rel="noopener">OpenStreetMap</a>'
        });
    }

    function escape(text) {
        const div = document.createElement('div');
        div.textContent = text ?? '';
        return div.innerHTML;
    }

    function ensure(id) {
        const element = document.getElementById(id);
        if (!element || typeof L === 'undefined') {
            return null;
        }
        let entry = maps[id];
        if (entry && entry.element !== element) {
            entry.map.remove();
            entry = null;
        }
        if (!entry) {
            const map = L.map(element, { zoomControl: true, attributionControl: true }).setView([-15.78, -47.93], 4);
            tiles().addTo(map);
            entry = { map, element, layer: L.layerGroup().addTo(map) };
            maps[id] = entry;
        }
        setTimeout(() => entry.map.invalidateSize(), 50);
        return entry;
    }

    // points: [{ lat, lng, accuracy, title, text, href, current, color }]
    function show(id, points, fit) {
        const entry = ensure(id);
        if (!entry) {
            return false;
        }
        entry.layer.clearLayers();
        const bounds = [];
        (points || []).forEach(p => {
            const color = p.color || (p.current ? '#6366f1' : '#94a3b8');
            if (p.accuracy && p.current) {
                L.circle([p.lat, p.lng], {
                    radius: Math.min(p.accuracy, 50000),
                    color, weight: 1, fillColor: color, fillOpacity: 0.12
                }).addTo(entry.layer);
            }
            const marker = L.circleMarker([p.lat, p.lng], {
                radius: p.current ? 9 : 5,
                color: '#fff', weight: 2, fillColor: color, fillOpacity: 1
            }).addTo(entry.layer);
            let html = '<strong>' + escape(p.title) + '</strong>';
            if (p.text) {
                html += '<br><span>' + escape(p.text) + '</span>';
            }
            if (p.href) {
                html += '<br><a href="' + encodeURI(p.href) + '">Abrir</a>';
            }
            marker.bindPopup(html);
            if (p.current) {
                marker.openPopup();
            }
            bounds.push([p.lat, p.lng]);
        });
        if (fit !== false && bounds.length === 1) {
            const p = points[0];
            const zoom = p.accuracy && p.accuracy > 2000 ? 11 : 16;
            entry.map.setView(bounds[0], zoom);
        } else if (fit !== false && bounds.length > 1) {
            entry.map.fitBounds(bounds, { padding: [30, 30], maxZoom: 16 });
        }
        return true;
    }

    function focus(id, lat, lng, zoom) {
        const entry = maps[id];
        if (entry) {
            entry.map.setView([lat, lng], zoom || 16);
        }
    }

    function destroy(id) {
        const entry = maps[id];
        if (entry) {
            entry.map.remove();
            delete maps[id];
        }
    }

    return { show, focus, destroy };
})();
