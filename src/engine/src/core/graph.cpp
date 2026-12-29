#include "gdl/engine/graph.hpp"

#include <algorithm>
#include <queue>
#include <unordered_map>
#include <unordered_set>

namespace gdl::engine {

const char* toString(NodeKind kind) noexcept {
    switch (kind) {
        case NodeKind::Input: return "Input";
        case NodeKind::Subgroup: return "Subgroup";
        case NodeKind::Aux: return "Aux";
        case NodeKind::Fx: return "Fx";
        case NodeKind::Master: return "Master";
    }
    return "?";
}

const char* toString(TapPoint tap) noexcept {
    switch (tap) {
        case TapPoint::PreDsp: return "pre-dsp";
        case TapPoint::PreFader: return "pre-fader";
        case TapPoint::PostFader: return "post-fader";
    }
    return "?";
}

template <typename T>
static T* findById(std::vector<T>& v, const Uuid& id) {
    auto it = std::find_if(v.begin(), v.end(), [&](const T& x) { return x.id == id; });
    return it == v.end() ? nullptr : &*it;
}

NodeDesc* GraphModel::findNode(const Uuid& id) { return findById(nodes, id); }
const NodeDesc* GraphModel::findNode(const Uuid& id) const {
    auto it = std::find_if(nodes.begin(), nodes.end(), [&](const NodeDesc& x) { return x.id == id; });
    return it == nodes.end() ? nullptr : &*it;
}
RouteDesc* GraphModel::findRoute(const Uuid& id) { return findById(routes, id); }
VcaDesc* GraphModel::findVca(const Uuid& id) { return findById(vcas, id); }
MuteGroupDesc* GraphModel::findMuteGroup(const Uuid& id) { return findById(muteGroups, id); }

RemovalReport GraphModel::previewRemoveNode(const Uuid& id) const {
    RemovalReport r;
    for (const auto& route : routes) {
        if (route.source == id || route.target == id) r.removedRoutes.push_back(route.id);
    }
    for (const auto& vca : vcas) {
        if (std::find(vca.members.begin(), vca.members.end(), id) != vca.members.end()) r.affectedVcas.push_back(vca.id);
    }
    for (const auto& mg : muteGroups) {
        if (std::find(mg.members.begin(), mg.members.end(), id) != mg.members.end()) r.affectedMuteGroups.push_back(mg.id);
    }
    return r;
}

RemovalReport GraphModel::removeNode(const Uuid& id) {
    RemovalReport r = previewRemoveNode(id);
    std::erase_if(routes, [&](const RouteDesc& route) { return route.source == id || route.target == id; });
    for (auto& vca : vcas) std::erase(vca.members, id);
    for (auto& mg : muteGroups) std::erase(mg.members, id);
    std::erase_if(nodes, [&](const NodeDesc& n) { return n.id == id; });
    return r;
}

bool ValidationResult::ok() const noexcept { return count(Severity::Error) == 0; }

std::size_t ValidationResult::count(Severity s) const noexcept {
    return static_cast<std::size_t>(
        std::count_if(issues.begin(), issues.end(), [&](const Issue& i) { return i.severity == s; }));
}

bool ValidationResult::has(IssueCode code) const noexcept {
    return std::any_of(issues.begin(), issues.end(), [&](const Issue& i) { return i.code == code; });
}

ValidationResult validate(const GraphModel& model, const ResourceLimits& limits) {
    ValidationResult result;
    auto error = [&](IssueCode c, const Uuid& s, std::string msg) {
        result.issues.push_back({Severity::Error, c, s, std::move(msg)});
    };
    auto warn = [&](IssueCode c, const Uuid& s, std::string msg) {
        result.issues.push_back({Severity::Warning, c, s, std::move(msg)});
    };

    if (model.nodes.size() > limits.maxNodes) error(IssueCode::ResourceLimit, {}, "Zu viele Knoten");
    if (model.routes.size() > limits.maxRoutes) error(IssueCode::ResourceLimit, {}, "Zu viele Routen");
    if (model.vcas.size() > limits.maxVcas) error(IssueCode::ResourceLimit, {}, "Zu viele VCAs");
    if (model.muteGroups.size() > limits.maxMuteGroups) error(IssueCode::ResourceLimit, {}, "Zu viele Mute-Gruppen");

    std::unordered_map<Uuid, std::size_t, UuidHash> index;
    std::unordered_set<Uuid, UuidHash> allIds;
    auto checkUnique = [&](const Uuid& id) {
        if (id.isNil() || !allIds.insert(id).second) error(IssueCode::DuplicateId, id, "ID fehlt oder ist doppelt vergeben");
    };

    std::unordered_map<int, Uuid> outputOwners;
    for (std::size_t i = 0; i < model.nodes.size(); ++i) {
        const auto& n = model.nodes[i];
        checkUnique(n.id);
        index[n.id] = i;
        if (n.channels != 1 && n.channels != 2) error(IssueCode::InvalidChannelCount, n.id, "Nur Mono oder Stereo");
        if (n.kind == NodeKind::Input) {
            if (n.inputBinding >= limits.externalInputs) error(IssueCode::InputBindingOutOfRange, n.id, "Eingangsbindung außerhalb des Bereichs");
            if (n.outputBinding >= 0) error(IssueCode::OutputBindingOnInput, n.id, "Eingangskanäle haben keine direkte Ausgangsbindung");
        } else {
            if (n.inputBinding >= 0) error(IssueCode::InputBindingOnBus, n.id, "Busse erhalten Audio nur über Routen");
            if (n.outputBinding >= limits.externalOutputs) error(IssueCode::OutputBindingOutOfRange, n.id, "Ausgangsbindung außerhalb des Bereichs");
            if (n.outputBinding >= 0) {
                auto [it, inserted] = outputOwners.emplace(n.outputBinding, n.id);
                if (!inserted) error(IssueCode::OutputBindingConflict, n.id, "Ausgang ist bereits einem anderen Bus zugeordnet");
            }
        }
    }

    // Routen prüfen und Adjazenz aufbauen (nur aktive Routen tragen Audio).
    const std::size_t n = model.nodes.size();
    std::vector<std::vector<std::size_t>> adj(n);
    std::vector<std::size_t> indeg(n, 0);
    struct Key {
        Uuid s, t;
        TapPoint tap;
        bool operator==(const Key&) const = default;
    };
    struct KeyHash {
        std::size_t operator()(const Key& k) const noexcept {
            return UuidHash{}(k.s) * 31u ^ UuidHash{}(k.t) ^ static_cast<std::size_t>(k.tap);
        }
    };
    std::unordered_set<Key, KeyHash> seen;
    for (const auto& r : model.routes) {
        checkUnique(r.id);
        auto si = index.find(r.source);
        auto ti = index.find(r.target);
        if (si == index.end() || ti == index.end()) {
            error(IssueCode::UnknownNode, r.id, "Route verweist auf unbekannten Knoten");
            continue;
        }
        if (r.source == r.target) {
            error(IssueCode::SelfRoute, r.id, "Route auf sich selbst erzeugt Rückkopplung");
            continue;
        }
        if (model.nodes[ti->second].kind == NodeKind::Input) {
            error(IssueCode::RouteIntoInput, r.id, "Eingangskanäle können kein Routenziel sein");
            continue;
        }
        if (!seen.insert({r.source, r.target, r.tap}).second) {
            error(IssueCode::DuplicateRoute, r.id, "Identische Route existiert bereits (kein implizites Summieren)");
            continue;
        }
        if (!r.enabled) continue;
        adj[si->second].push_back(ti->second);
        ++indeg[ti->second];
    }

    // Kahn-Sortierung, stabil in Modellreihenfolge.
    std::vector<std::size_t> order;
    order.reserve(n);
    {
        std::vector<std::size_t> deg = indeg;
        std::priority_queue<std::size_t, std::vector<std::size_t>, std::greater<>> ready;
        for (std::size_t i = 0; i < n; ++i) {
            if (deg[i] == 0) ready.push(i);
        }
        while (!ready.empty()) {
            const auto v = ready.top();
            ready.pop();
            order.push_back(v);
            for (auto w : adj[v]) {
                if (--deg[w] == 0) ready.push(w);
            }
        }
        if (order.size() != n) {
            for (std::size_t i = 0; i < n; ++i) {
                if (deg[i] > 0) error(IssueCode::Cycle, model.nodes[i].id, "Knoten liegt in einem Routing-Zyklus: " + model.nodes[i].name);
            }
        }
    }

    // Doppelpfade: Anzahl unterschiedlicher Pfade je Eingang zu jedem Bus.
    if (order.size() == n) {
        std::vector<std::size_t> inputs;
        for (std::size_t i = 0; i < n; ++i) {
            if (model.nodes[i].kind == NodeKind::Input) inputs.push_back(i);
        }
        for (auto in : inputs) {
            std::vector<std::uint32_t> paths(n, 0);
            paths[in] = 1;
            for (auto v : order) {
                if (paths[v] == 0) continue;
                for (auto w : adj[v]) paths[w] = std::min<std::uint32_t>(paths[w] + paths[v], 1000000u);
            }
            for (std::size_t t = 0; t < n; ++t) {
                if (t != in && paths[t] > 1) {
                    warn(IssueCode::ParallelPath, model.nodes[in].id,
                         model.nodes[in].name + " erreicht " + model.nodes[t].name + " über " + std::to_string(paths[t]) +
                             " Pfade (Signal wird mehrfach summiert)");
                }
            }
        }
    }

    for (const auto& vca : model.vcas) {
        checkUnique(vca.id);
        std::unordered_set<Uuid, UuidHash> members;
        for (const auto& m : vca.members) {
            if (!index.contains(m)) error(IssueCode::VcaUnknownMember, vca.id, "VCA-Mitglied existiert nicht");
            if (!members.insert(m).second) warn(IssueCode::VcaDuplicateMember, vca.id, "Doppelte VCA-Mitgliedschaft wird ignoriert");
        }
    }
    for (const auto& mg : model.muteGroups) {
        checkUnique(mg.id);
        for (const auto& m : mg.members) {
            if (!index.contains(m)) error(IssueCode::MuteGroupUnknownMember, mg.id, "Mute-Gruppen-Mitglied existiert nicht");
        }
    }

    if (result.ok()) result.topologicalOrder = std::move(order);
    return result;
}

}  // namespace gdl::engine
