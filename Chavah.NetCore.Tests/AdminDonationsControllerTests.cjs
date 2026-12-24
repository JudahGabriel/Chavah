const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const vm = require("node:vm");
const { test } = require("node:test");
const ts = require("../Chavah.NetCore/node_modules/typescript");

function createController(api) {
    const context = vm.createContext({ console, Date, Number, Math, App: { controller() {} } });
    for (const file of ["common/List.ts", "Controllers/AdminDonationsController.ts"]) {
        const source = fs.readFileSync(path.join(__dirname, "../Chavah.NetCore/wwwroot/js", file), "utf8");
        vm.runInContext(ts.transpileModule(source, {
            compilerOptions: { target: ts.ScriptTarget.ES2018 }
        }).outputText, context);
        context.List = context.BitShuva.Chavah.List;
    }
    return new context.BitShuva.Chavah.AdminDonationsController(api);
}

function fillDonation(controller) {
    controller.artists = [{ id: "artists/1", name: "Artist", images: [], bio: "" }];
    controller.selectedArtistId = "artists/1";
    controller.recordedDonationAmount = 30.5;
    controller.donorName = "Donor";
    controller.donorEmail = "donor@example.com";
    controller.donationDate = new Date(2026, 11, 23);
}

test("loads every artist page before enabling donation entry", async () => {
    const firstPage = Array.from({ length: 256 }, (_, i) => ({ id: `artists/${i}`, name: `Artist ${i}` }));
    const requests = [];
    const controller = createController({
        getAll(search, skip, take) {
            requests.push({ search, skip, take });
            return Promise.resolve({
                items: skip === 0 ? firstPage : [{ id: "artists/last", name: "Last artist" }],
                skip, take, total: 257
            });
        }
    });

    await controller.loadArtists();

    assert.equal(controller.artists.length, 257);
    assert.equal(controller.artists[256].id, "artists/last");
    assert.deepEqual(requests.map(r => r.skip), [0, 256]);
    assert.equal(controller.isLoadingArtists, false);
    assert.equal(controller.artistLoadError, "");
});

test("shows an artist loading failure instead of enabling a partial list", async () => {
    const controller = createController({
        getAll() { return Promise.reject(new Error("Unavailable")); }
    });
    await controller.loadArtists();
    assert.equal(controller.isLoadingArtists, false);
    assert.ok(controller.artistLoadError);
    assert.equal(controller.artists.length, 0);
    assert.equal(controller.canSaveDonation, false);
});

test("saves cents and the entered calendar day, suppresses duplicate clicks, then refreshes pending donations", async () => {
    let finish;
    const requests = [];
    let pendingRefreshes = 0;
    const controller = createController({
        recordDonation(artistId, donation) {
            requests.push({ artistId, donation });
            return new Promise(resolve => { finish = resolve; });
        },
        getDueDonations() {
            pendingRefreshes++;
            return Promise.resolve([]);
        }
    });
    fillDonation(controller);

    controller.saveDonation();
    controller.saveDonation();

    assert.equal(requests.length, 1);
    assert.equal(requests[0].artistId, "artists/1");
    assert.equal(requests[0].donation.amount, 30.5);
    assert.equal(requests[0].donation.donorName, "Donor");
    assert.equal(requests[0].donation.donorEmail, "donor@example.com");
    assert.equal(requests[0].donation.date, "2026-12-23T00:00:00");
    assert.equal(requests[0].donation.distributionDate, null);
    assert.equal(controller.isSavingDonation, true);

    finish();
    await new Promise(resolve => setImmediate(resolve));

    assert.equal(controller.isSavingDonation, false);
    assert.equal(controller.donationSaved, true);
    assert.equal(controller.recordedDonationAmount, null);
    assert.equal(controller.donorName, "");
    assert.equal(controller.donorEmail, "");
    assert.equal(pendingRefreshes, 1);
    controller.saveDonation();
    assert.equal(requests.length, 1);
});

test("keeps donation details available for retry after a save failure", async () => {
    const controller = createController({
        recordDonation() { return Promise.reject(new Error("Database unavailable")); }
    });
    fillDonation(controller);
    controller.saveDonation();
    await new Promise(resolve => setImmediate(resolve));
    assert.equal(controller.isSavingDonation, false);
    assert.equal(controller.donationSaved, false);
    assert.ok(controller.donationSaveError);
    assert.equal(controller.recordedDonationAmount, 30.5);
    assert.equal(controller.donorEmail, "donor@example.com");
    assert.equal(controller.canSaveDonation, true);
});

test("does not submit invalid dollar amounts or incomplete details", () => {
    const controller = createController({
        recordDonation() { assert.fail("Invalid donation must not be submitted"); }
    });
    for (const amount of [0, -1, 0.001, NaN, Infinity]) {
        fillDonation(controller);
        controller.recordedDonationAmount = amount;
        assert.equal(controller.canSaveDonation, false);
        controller.saveDonation();
    }
    for (const [field, value] of [
        ["selectedArtistId", null], ["donorName", " "],
        ["donorName", undefined], ["donorEmail", undefined],
        ["donorEmail", "not-an-email"], ["donationDate", null],
        ["donationDate", new Date(NaN)]
    ]) {
        fillDonation(controller);
        controller[field] = value;
        assert.equal(controller.canSaveDonation, false);
        controller.saveDonation();
    }
});
