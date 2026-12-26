Food mod authors can make their foods work with Eternal Stew by adding one of our visual tags to the item. The tag tells Eternal Stew two things: that the item can be used as a stew ingredient, and which stew texture to use. The food still needs satiety/food nutrition values or it will be rejected. The Eternal Stew tag only handles compatibility and stew visuals.

Use the included `visual-tokens.json` as the reference (EternalStew\assets\eternalstew\config\internal\visual-tokens.json). Pick a token, then convert dots to dashes.

Token to tag conversion examples by category:

meat.red              -> eternalstew-meat-red
meat.fish             -> eternalstew-meat-fish
vegetable.carrot      -> eternalstew-vegetable-carrot
vegetable.mushroom    -> eternalstew-vegetable-mushroom
grain.spelt           -> eternalstew-grain-spelt
fruit.blueberry       -> eternalstew-fruit-blueberry
cheese.cheddar        -> eternalstew-cheese-cheddar

This is just a partial example list, full list of tokens can be found in the visual-tokens.json.

Example token:

```json
{ "token": "meat.red", "broadCategory": "meat", "textureCode": "meat", "textureName": "group6" }
```

Becomes item tag: "eternalstew-meat-red"

If you're not interested in picking a specific token/texture, you can also use a generic token:

vegetable.generic -> eternalstew-vegetable-generic
fruit.generic     -> eternalstew-fruit-generic
grain.generic     -> eternalstew-grain-generic
cheese.generic    -> eternalstew-cheese-generic

Example:

"tags": [ "eternalstew-meat-generic" ]
"tagsByType": [ "eternalstew-vegetable-generic]

"tagsByType": {
    "primemeat-raw": [ "eternalstew-meat-generic" ]
}

This tells Eternal Stew to accept the item as a meat and use the generic meat stew visual (which is currently the redmeat texture).

There are two ways to add tags, using "tags" or "tagsByType": Use tags when every variant in the item file should get the same Eternal Stew tag. Use tagsByType when only some variants should be tagged, when you need wildcard matching, or when different variants should use different Eternal Stew visuals.

Actual Butchering example, in `assets/butchering/itemtypes/food/primemeat.json`:

Using tagsByType:

```json
{
  "enabled": true,
  "code": "primemeat",
  "maxstacksize": 64,

  "tagsByType": {
    "primemeat-raw": [ "eternalstew-meat-red" ],
    "primemeat-cooked": [ "eternalstew-meat-red" ],
    "primemeat-curedhealing": [ "eternalstew-meat-red" ]
  },

  "attributes": {
    ...
  }
}
```

Or using wildcards (must use tagsByType if using wildcards):

```json
{
  "enabled": true,
  "code": "primemeat",
  "maxstacksize": 64,

  "tagsByType": {
    "primemeat-*": [ "eternalstew-meat-red" ]
  },

  "attributes": {
    ...
  }
}
```
Example using tags:

```json
{
  "enabled": true,
  "code": "primemeat",
  "maxstacksize": 64,
  "tags": [ "eternalstew-meat-red" ],
  "variantgroups": [
    {
      "code": "type",
      "states": [ "raw", "curedhealing", "cooked", "healing" ]
    }
  ]
}
```
------------------------------------------------

Add custom compatibility rules in ModConfig/eternalstew_ingredient_rules.json. This file is created automatically the first time Eternal Stew runs. Add new entries inside the rules array. Rules in this file are loaded in addition to the shipped rules, and local rules take priority if they match the same item.

Example:
```json
{
  "id": "my-mod-food",
  "accept": true,
  "broadCategory": "meat",
  "visualToken": "meat.red",
  "codes": [ "mymod:sausage-*" ]
}
```
The id can be anything as it's only used as the name for the entry. Codes matches item codes, including wildcards. visualToken chooses which Eternal Stew/vanilla meal texture to use. broadCategory controls the broad food type used by Eternal Stew. If you want to block an item, set "accept": false.

## Liquid rules

Liquid rules use the same fields as solid ingredient rules. Liquids do not use `broadCategory`. Shipped rules are in `assets/eternalstew/config/liquids-visuals-and-acceptance.json`. Local rules belong in `ModConfig/eternalstew_liquid_rules.json`, which Eternal Stew creates on first run. Local rules take priority over shipped rules.

Rules match the contained liquid item. They apply to liquids poured directly into the pot and to liquid components of prepared meals. The liquid must still have valid containable properties and a positive items-per-litre value. `accept: true` allows a liquid even when it contributes no satiety; `accept: false` blocks it. Unmatched liquids retain the existing water and nutrition-based acceptance behavior. Nutrition and cooked-meal multipliers continue to come from the liquid and meal data.

```json
{
  "version": 1,
  "rules": [
    {
      "id": "my-water",
      "accept": true,
      "visualToken": "liquid.water",
      "codes": ["mymod:waterportion-*"]
    },
    {
      "id": "my-tea",
      "accept": true,
      "visualToken": "liquid.tea-broth",
      "codes": ["mymod:teaportion-*"]
    },
    {
      "id": "reject-unwanted-liquid",
      "accept": false,
      "codes": ["mymod:industrialfluidportion"]
    }
  ]
}
```
