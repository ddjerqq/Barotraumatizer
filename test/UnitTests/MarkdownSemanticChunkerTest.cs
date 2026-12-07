using Barotraumatizer.Chunk;

namespace UnitTests;

[TestFixture]
public class MarkdownSemanticChunkerTest
{
    [Test]
    public void Chunk_ShouldSplitMarkdownIntoChunks()
    {
        const string article =
            "# 40mm Acid Grenade\n\nVersion: 1.8.7.0\n\n## Specifications\n\n| Field | Value |\n| --- | --- |\n| Description | Ammunition for grenade launcher. Filled with acid, causing acid burns when it explodes. |\n| Ammo Type | ranged |\n| Explosion Afflictions | acidburn = 30; acidburn = 15, chance = 0.2; stun = 0.5; |\n| Explosion Range | 5 |\n| Aftereffect | Acid Burn |\n| Aftereffect Range | 1.5 |\n| Aftereffect Duration | 10 |\n| Projectile |  |\n| Used By | Grenade Launcher |\n| Used By 2 | Rifle |\n| Max Stack | 8 |\n\n## Crafting & Deconstruction\n\n| Field | Value |\n| --- | --- |\n| Talent | What a Stench! |\n| Fabricator Materials | Iron<br>Sulphuric Acid<br>Phosphorus |\n| Deconstructor Materials | Iron<br>Sulphuric Acid |\n| Fabricator Skill | weapons |\n| Fabricator Skill Level | 30 |\n| Fabricator Time | 10 |\n| Deconstructor Time | 5 |\n| Fabricator | yes |\n| Deconstructor | yes |\n\n## Store Availability & Pricing\n\n| Field | Value |\n| --- | --- |\n| Base Price | 130 |\n| Outpost Multiplier | 1.5 |\n| Outpost Unbuyable | true |\n| City Multiplier | 1.25 |\n| City Unbuyable | true |\n| Research Multiplier | 1.25 |\n| Research Unbuyable | true |\n| Military Multiplier | 0.9 |\n| Military Unbuyable | true |\n| Mine Multiplier | 1.25 |\n| Mine Unbuyable | true |\n| Armory Multiplier | 0.9 |\n| Armory Unbuyable | true |\n\n## Container Behavior\n\n| Field | Value |\n| --- | --- |\n| Preferred Container 1 | secarmcab |\n| Min Amount 1 | 0 |\n| Max Amount 1 | 0 |\n| Spawn Probability 1 | 0 |\n| Preferred Container 2 | wreckarmcab |\n| Min Amount 2 | 1 |\n| Max Amount 2 | 3 |\n| Spawn Probability 2 | 0.2 |\n| Preferred Container 3 | abandonedarmcab |\n| Min Amount 3 | 1 |\n| Max Amount 3 | 3 |\n| Spawn Probability 3 | 0.2 |\n\n## Technical Details\n\n| Field | Value |\n| --- | --- |\n| Identifier | 40mmchemgrenade |\n| Category | Weapon |\n| Tags | smallitem,grenade |\n\n40mm Acid Grenades are Grenade Launcher and Rifle ammunition.\n\n## Description\n\n40mm Acid Grenades are a special type of ammunition for the Grenade Launcher and Rifle. They can only be crafted by a Medical Doctor with the What a Stench! talent.\n\n## Function\n\nThey cause moderate amounts of Acid Burn and leave behind clouds of acid causing Acid Burn over time.\n\n## Related Talents\n\nWhat a Stench!\n\n## See Also\n\n*40mm Grenade\n*40mm Stun Grenade\n*40mm Mini Nuke";

        var chunks = MarkdownSemanticChunker.Chunk(article);

        Assert.That(chunks, Has.Count.EqualTo(8));

        string[] expectedChunks =
        [
            "# 40mm Acid Grenade\n## Specifications\n\n| Field | Value |\n| --- | --- |\n| Description | Ammunition for grenade launcher. Filled with acid, causing acid burns when it explodes. |\n| Ammo Type | ranged |\n| Explosion Afflictions | acidburn = 30; acidburn = 15, chance = 0.2; stun = 0.5; |\n| Explosion Range | 5 |\n| Aftereffect | Acid Burn |\n| Aftereffect Range | 1.5 |\n| Aftereffect Duration | 10 |\n| Projectile |  |\n| Used By | Grenade Launcher |\n| Used By 2 | Rifle |\n| Max Stack | 8 |",
            "# 40mm Acid Grenade\n## Crafting & Deconstruction\n\n| Field | Value |\n| --- | --- |\n| Talent | What a Stench! |\n| Fabricator Materials | Iron<br>Sulphuric Acid<br>Phosphorus |\n| Deconstructor Materials | Iron<br>Sulphuric Acid |\n| Fabricator Skill | weapons |\n| Fabricator Skill Level | 30 |\n| Fabricator Time | 10 |\n| Deconstructor Time | 5 |\n| Fabricator | yes |\n| Deconstructor | yes |",
            "# 40mm Acid Grenade\n## Store Availability & Pricing\n\n| Field | Value |\n| --- | --- |\n| Base Price | 130 |\n| Outpost Multiplier | 1.5 |\n| Outpost Unbuyable | true |\n| City Multiplier | 1.25 |\n| City Unbuyable | true |\n| Research Multiplier | 1.25 |\n| Research Unbuyable | true |\n| Military Multiplier | 0.9 |\n| Military Unbuyable | true |\n| Mine Multiplier | 1.25 |\n| Mine Unbuyable | true |\n| Armory Multiplier | 0.9 |\n| Armory Unbuyable | true |",
            "# 40mm Acid Grenade\n## Container Behavior\n\n| Field | Value |\n| --- | --- |\n| Preferred Container 1 | secarmcab |\n| Min Amount 1 | 0 |\n| Max Amount 1 | 0 |\n| Spawn Probability 1 | 0 |\n| Preferred Container 2 | wreckarmcab |\n| Min Amount 2 | 1 |\n| Max Amount 2 | 3 |\n| Spawn Probability 2 | 0.2 |\n| Preferred Container 3 | abandonedarmcab |\n| Min Amount 3 | 1 |\n| Max Amount 3 | 3 |\n| Spawn Probability 3 | 0.2 |",
            "# 40mm Acid Grenade\n## Technical Details\n\n| Field | Value |\n| --- | --- |\n| Identifier | 40mmchemgrenade |\n| Category | Weapon |\n| Tags | smallitem,grenade |\n\n40mm Acid Grenades are Grenade Launcher and Rifle ammunition.",
            "# 40mm Acid Grenade\n## Description\n\n40mm Acid Grenades are a special type of ammunition for the Grenade Launcher and Rifle. They can only be crafted by a Medical Doctor with the What a Stench! talent.",
            "# 40mm Acid Grenade\n## Function\n\nThey cause moderate amounts of Acid Burn and leave behind clouds of acid causing Acid Burn over time.",
            "# 40mm Acid Grenade\n## Related Talents\n\nWhat a Stench!",
        ];
        
        Assert.That(chunks, Is.EquivalentTo(expectedChunks));
    }
}