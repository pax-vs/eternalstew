# Eternal Stew configuration

Edit `ModConfig/eternalstew_config.json` and restart the game or server. Existing config files receive new keys automatically on the next start.

On multiplayer servers, server settings come from the server's config and are synced to clients. Each player controls `show-bonus-hud` in their own client config. Numeric values outside the listed ranges are clamped when loaded.

| Setting | Default | Scope | Effect |
| --- | --- | --- | --- |
| `simmer-burn-mult` | `0.25` | Server | Multiplies stove fuel use while a pot is above it and the stew is not in the kept-warm stage. Range: 0.05 to 2. |
| `keepwarm-burn-mult` | `0.125` | Server | Multiplies stove fuel use while cooked stew is kept warm and no ingredients are waiting to simmer. Range: 0.05 to 2. |
| `max-fuel-items` | `32` | Server | Maximum number of individual fuel pieces the stove can hold at once. Range: 4 to 128. |
| `max-ingredient-items` | `64` | Server | Maximum solid ingredient units in the pot, counting cooked contents and pending additions. Range: 8 to 256. |
| `simmer-duration-mult` | `3` | Server | Multiplies the calculated time needed to simmer newly added ingredients. Range: 0.1 to 5. |
| `bowl-satiety-target` | `600` | Server | Target satiety for a full bowl serving; controls how much nutrition it draws from the pot when available. Range: 50 to 5000. |
| `bowl-fresh-hours` | `21` | Server | Fresh period assigned to newly served bowls and their contents before they begin to rot. Range: 0.1 to 720 in-game hours. Refilling an existing bowl preserves its spoilage state. |
| `bowl-rot-hours` | `3` | Server | Time assigned to newly served bowls and their contents to finish rotting after the fresh period. Range: 0.1 to 720 in-game hours. |
| `show-stew-age-in-pot-info` | `true` | Server | Shows stew age in the pot's block info. |
| `allow-poisonous-mushrooms` | `false` | Server | Keeps mushrooms with negative health out of the stew; enabling it permits them. |
| `show-bonus-hud` | `true` | Each player's client | Shows the temporary warmth and hunger bonus window. The server does not override this preference. The window's X dismisses the current bonus display until a new bonus is applied. |
| `enable-age-bonuses` | `true` | Server | Allows warmth and reduced hunger rate bonuses from aged stew. When false, even bowls served earlier cannot apply these bonuses. |
| `warmth-bonus-scale` | `1` | Server | Multiplies the warmth gain after the normal age calculation. Range: 0 to 3. Values below 1 weaken the effect, values above 1 strengthen it, and 0 removes it. Eating stew cannot raise body temperature above 45°C; the bonus window shows the warmth actually gained. |
| `hunger-rate-bonus-scale` | `1` | Server | Multiplies the reduction in hunger rate after the normal age calculation. Range: 0 to 3. Values below 1 weaken the effect, values above 1 strengthen it, and 0 removes it. At the time of eating, the stew modifier cannot lower the effective hunger rate below 0.1×. Bonus duration is unchanged. |
| `enable-cooked-meal-multiplier` | `true` | Server | When true, vanilla and ACA/EF cooked-meal multiplier contribute to pot nutrition and Balanced Diet's category multiplier increases or decreases the nutrition available from a filled bowl. When false, newly added food and the filled bowl use a net 1× cooked-meal multiplier. The serving calculation still aims for `bowl-satiety-target` raw nutrition. |
| `bowl-satiety-output-scale` | `1` | Server | Scales the satiety shown and received from newly served bowls when `enable-cooked-meal-multiplier` is `false`. Range: 0.5 to 2. The pot's total satiety display includes this scale, while the amount of raw nutrition drawn per bowl and hydration stay the same. Has no effect while enable-cooked-meal-multiplier is enabled. |
| `enable-bowl-nutrition` | `true` | Server | When false, newly served bowls provide satiety in the `NoNutrition` category instead of raising the five food nutrition bars. |

Ingredient and liquid acceptance and visual rules use separate files: `ModConfig/eternalstew_ingredient_rules.json` and `ModConfig/eternalstew_liquid_rules.json`. See food_compat.md for their format.
