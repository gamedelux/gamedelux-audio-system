// Validierung des Routing-Graphen und Abnahmekriterien aus Phase 3 des Masterplans.

#include "rig.hpp"
#include "test_harness.hpp"

using namespace gdltest;

TEST_CASE("Graph: Zyklus wird abgelehnt (Subgroup A -> B -> A)") {
    Rig r;
    auto a = r.bus(NodeKind::Subgroup, "A");
    auto b = r.bus(NodeKind::Subgroup, "B");
    r.route(a, b);
    r.route(b, a);
    auto res = r.commit();
    CHECK(!res.committed);
    CHECK(res.validation.has(IssueCode::Cycle));
}

TEST_CASE("Graph: Selbstroute und Route in Eingang werden abgelehnt") {
    Rig r;
    auto in = r.input("Mic", 0);
    auto g = r.bus(NodeKind::Subgroup, "G");
    r.route(g, g);
    auto res = r.commit();
    CHECK(!res.committed && res.validation.has(IssueCode::SelfRoute));
    r.model.routes.clear();
    r.route(g, in);
    res = r.commit();
    CHECK(!res.committed && res.validation.has(IssueCode::RouteIntoInput));
}

TEST_CASE("Graph: identische Route wird abgelehnt (kein implizites Summieren)") {
    Rig r;
    auto in = r.input("Game", 0);
    auto m = r.bus(NodeKind::Master, "Master", 0);
    r.route(in, m);
    r.route(in, m);
    auto res = r.commit();
    CHECK(!res.committed);
    CHECK(res.validation.has(IssueCode::DuplicateRoute));
}

TEST_CASE("Graph: direkter + Subgroup-Pfad erzeugt Doppelpfad-Warnung, bleibt aber gültig") {
    Rig r;
    auto in = r.input("Game", 0);
    auto g = r.bus(NodeKind::Subgroup, "Gaming");
    auto m = r.bus(NodeKind::Master, "Master", 0);
    r.route(in, g);
    r.route(g, m);
    r.route(in, m);
    auto res = r.commit();
    CHECK(res.committed);
    CHECK(res.validation.has(IssueCode::ParallelPath));
    CHECK(res.validation.count(Severity::Warning) == 1);
}

TEST_CASE("Graph: Ausgang doppelt belegt und Bindungen außerhalb des Bereichs") {
    Rig r;
    r.bus(NodeKind::Master, "A", 0);
    r.bus(NodeKind::Master, "B", 0);
    auto res = r.commit();
    CHECK(res.validation.has(IssueCode::OutputBindingConflict));
    Rig r2;
    r2.input("X", 99);
    r2.bus(NodeKind::Aux, "Y", 99);
    res = r2.commit();
    CHECK(res.validation.has(IssueCode::InputBindingOutOfRange));
    CHECK(res.validation.has(IssueCode::OutputBindingOutOfRange));
}

TEST_CASE("Graph: Knoten löschen entfernt Routen und Gruppenmitgliedschaften, Quellen bleiben") {
    Rig r;
    auto a = r.input("A", 0);
    auto b = r.input("B", 1);
    auto g = r.bus(NodeKind::Subgroup, "G");
    auto m = r.bus(NodeKind::Master, "M", 0);
    auto ra = r.route(a, g);
    auto rb = r.route(b, g);
    r.route(g, m);
    VcaDesc v;
    v.id = Uuid::generate();
    v.members = {a, g};
    r.model.vcas.push_back(v);
    const auto preview = r.model.previewRemoveNode(g);
    CHECK(preview.removedRoutes.size() == 3);
    CHECK(r.model.nodes.size() == 4);  // Vorschau ändert nichts
    r.model.removeNode(g);
    CHECK(r.model.findNode(a) && r.model.findNode(b) && r.model.findNode(m));
    CHECK(!r.model.findRoute(ra) && !r.model.findRoute(rb));
    CHECK(r.model.routes.empty());
    CHECK(r.model.vcas[0].members.size() == 1);
    CHECK(r.commit().committed);
}

TEST_CASE("Graph: deaktivierte Route schließt keinen Zyklus") {
    Rig r;
    auto a = r.bus(NodeKind::Subgroup, "A");
    auto b = r.bus(NodeKind::Subgroup, "B");
    r.route(a, b);
    auto back = r.route(b, a);
    r.model.findRoute(back)->enabled = false;
    CHECK(r.commit().committed);
}
