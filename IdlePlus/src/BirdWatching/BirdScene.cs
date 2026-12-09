using System;
using System.Collections.Generic;
using Databases;
using IdlePlus.Utilities;
using Scripts.Shared.Data.Content.Skills;
using Tasks;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace IdlePlus.BirdWatching {

	/// <summary>
	/// A little life on the Bird Watching page: the pets you own waddle in,
	/// look up at the sky for a while and wander off again, and now and then a
	/// bird flies over. Clicking a bird counts as one more sighting.
	/// Nothing here leaves the mod: bird watching is the mod's own skill.
	/// </summary>
	public static class BirdScene {

		private const int MostPets = 5, MostBirds = 1;
		private const float PetSize = 92f, BirdSize = 58f;

		private class Walker {
			public RectTransform Rect;
			public float X, Stop, Speed, Phase, Until, Ground;
			public int State;       // 0 walking in, 1 watching, 2 walking off
			public bool Right;
			public Sprite Pet;
			public float Near, Size;   // 0 far away .. 1 close by, and how large that makes it
		}

		private class Flyer {
			public RectTransform Rect;
			public float X, Height, Speed, Phase;
			public bool Right;
		}

		private static RectTransform _scene;
		private static readonly List<Walker> Walkers = new List<Walker>();
		private static readonly List<Flyer> Flyers = new List<Flyer>();
		private static readonly List<Sprite> Pets = new List<Sprite>();
		private static readonly List<Sprite> Bag = new List<Sprite>();
		private static readonly System.Random Random = new System.Random();
		private static float _nextPet, _nextBird, _nextPetList;
		private static bool _loggedError;

		private static float Between(float low, float high) => low + (float)Random.NextDouble() * (high - low);

		public static void Build(RectTransform page) {
			var made = new GameObject("IdlePlusBirdScene");
			_scene = made.AddComponent<RectTransform>();
			_scene.SetParent(page, false);
			_scene.anchorMin = Vector2.zero; _scene.anchorMax = Vector2.one;
			_scene.offsetMin = _scene.offsetMax = Vector2.zero;
			_scene.SetAsLastSibling();
			_nextPet = _nextBird = 0;
		}

		public static void Forget() {
			_scene = null;
			Walkers.Clear(); Flyers.Clear(); Pets.Clear();
			_nextPetList = 0;
		}

		/// <summary>The page was closed: everyone goes home.</summary>
		public static void Clear() {
			foreach (var walker in Walkers) if (walker.Rect != null) Object.Destroy(walker.Rect.gameObject);
			foreach (var flyer in Flyers) if (flyer.Rect != null) Object.Destroy(flyer.Rect.gameObject);
			Walkers.Clear(); Flyers.Clear();
			_nextPet = _nextBird = 0;
		}

		// The pictures of the pets the player owns, each at the highest tier owned.
		private static string _petsLogged;

		private static void FindPets() {
			Pets.Clear();
			var names = new List<string>();
			try {
				// What is in the inventory.
				var owned = new HashSet<int>();
				var data = Player.PlayerData.Instance;
				var slots = data != null && data.Inventory != null ? data.Inventory.InventoryItems : null;
				for (var i = 0; slots != null && i < slots.Length; i++)
					if (slots[i] != null && slots[i].Item != null && slots[i].ItemAmount > 0) owned.Add(slots[i].Item.ItemId);

				// Each kind of pet with its tiers, lowest first.
				var kinds = new List<List<int>>();
				var tiers = PetDatabase.PetTierIds;
				var basics = PetDatabase.PetItemIds;
				var listed = new HashSet<int>();
				if (basics != null)
					foreach (var pair in basics) {
						var ids = new List<int> { pair.Value };
						listed.Add(pair.Value);
						if (tiers != null && tiers.TryGetValue(pair.Key, out var more) && more != null)
							foreach (var id in more) if (listed.Add(id)) ids.Add(id);
						kinds.Add(ids);
					}
				var fighters = PetDatabase.CombatPets;
				if (fighters != null) {
					var byKind = new Dictionary<int, List<int>>();
					foreach (var id in fighters) {
						if (listed.Contains(id)) continue;
						var kind = id;
						try { var basic = PetDatabase.GetBaseItemForPetItemId(id); if (basic != null) kind = basic.ItemId; } catch { /* its own kind */ }
						if (!byKind.TryGetValue(kind, out var ids)) { byKind[kind] = ids = new List<int>(); kinds.Add(ids); if (kind != id && !listed.Contains(kind)) ids.Add(kind); }
						if (!ids.Contains(id)) ids.Add(id);
					}
				}

				// Of each kind, the best tier that is in the inventory. A pet that is worn is not in it:
				// the game then still says the kind is owned, and its first tier stands in.
				foreach (var ids in kinds) {
					Item item = null;
					for (var i = ids.Count - 1; i >= 0 && item == null; i--)
						if (owned.Contains(ids[i])) ItemDatabase.ItemList.TryGetValue(ids[i], out item);
					if (item == null) {
						var worn = false;
						try { worn = PetDatabase.PetTypeOfAnyTierIsOwned(ids[0]); } catch { /* not owned */ }
						if (!worn) continue;
						try { var tier = PetDatabase.GetTierOfEquippedCombatPet(); if (tier >= 0 && tier < ids.Count) ItemDatabase.ItemList.TryGetValue(ids[tier], out item); } catch { /* the first tier */ }
						if (item == null) ItemDatabase.ItemList.TryGetValue(ids[0], out item);
					}
					if (item == null) continue;
					try {
						var sprite = item.LoadSpriteFromResources();
						if (sprite == null || Pets.Contains(sprite)) continue;
						Pets.Add(sprite);
						names.Add(item.Name);
					} catch { /* a pet without a picture stays home */ }
				}
			} catch (Exception e) { IdleLog.Error("Bird watching: couldn't work out which pets you own.", e); }
			var line = string.Join(", ", names);
			if (line != _petsLogged) { _petsLogged = line; IdleLog.Info($"Bird watching: {Pets.Count} of your pets may come by: {line}."); }
		}

		private static Image Make(string name, Sprite sprite, float size) {
			var made = new GameObject(name);
			var rect = made.AddComponent<RectTransform>();
			rect.SetParent(_scene, false);
			rect.anchorMin = rect.anchorMax = Vector2.zero;
			rect.pivot = new Vector2(0.5f, 0f);
			rect.sizeDelta = new Vector2(size, size);
			var image = made.AddComponent<Image>();
			image.sprite = sprite;
			image.preserveAspect = true;
			image.raycastTarget = false;
			return image;
		}

		public static void Tick() {
			if (_scene == null) return;
			try {
				var now = Time.unscaledTime;
				var passed = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
				var width = _scene.rect.width;
				var height = _scene.rect.height;
				if (width < 200 || height < 200) return;

				if (now >= _nextPetList) { FindPets(); _nextPetList = now + (Pets.Count == 0 ? 5f : 60f); }
				if (now >= _nextPet) {
					_nextPet = now + Between(3f, 11f);
					if (Walkers.Count < MostPets && Pets.Count > 0) AddWalker(width);
				}
				if (now >= _nextBird) {
					_nextBird = now + Between(30f, 80f);
					if (Flyers.Count < MostBirds) AddFlyer(width, height);
				}

				for (var i = Walkers.Count - 1; i >= 0; i--) {
					var walker = Walkers[i];
					if (walker.Rect == null) { Walkers.RemoveAt(i); continue; }
					walker.Phase += passed;
					float lean, lift = 0;
					if (walker.State == 1) {
						// Head back, looking at the sky, swaying a little.
						lean = (walker.Right ? 15f : -15f) + Mathf.Sin(walker.Phase * 1.4f) * 2.5f;
						if (now >= walker.Until) {
							walker.State = 2;
							walker.Right = Random.Next(2) == 0;
							walker.Stop = walker.Right ? width + PetSize : -PetSize;
						}
					} else {
						// Waddling: side to side with a small hop on each step.
						walker.X += (walker.Right ? 1 : -1) * walker.Speed * passed;
						lean = Mathf.Sin(walker.Phase * 9f) * 9f;
						lift = Mathf.Abs(Mathf.Sin(walker.Phase * 9f)) * 5f * walker.Size;
						var there = walker.Right ? walker.X >= walker.Stop : walker.X <= walker.Stop;
						if (there && walker.State == 0) { walker.State = 1; walker.Until = now + Between(6f, 18f); walker.Phase = 0; }
						else if (there) { Object.Destroy(walker.Rect.gameObject); Walkers.RemoveAt(i); continue; }
					}
					walker.Rect.anchoredPosition = new Vector2(walker.X, walker.Ground + lift);
					walker.Rect.localScale = new Vector3(walker.Right ? -walker.Size : walker.Size, walker.Size, 1); // the pets are drawn facing left
					walker.Rect.localRotation = Quaternion.Euler(0, 0, lean);
				}

				for (var i = Flyers.Count - 1; i >= 0; i--) {
					var flyer = Flyers[i];
					if (flyer.Rect == null) { Flyers.RemoveAt(i); continue; }
					flyer.Phase += passed;
					flyer.X += (flyer.Right ? 1 : -1) * flyer.Speed * passed;
					if (flyer.X < -BirdSize * 2 || flyer.X > width + BirdSize * 2) { Object.Destroy(flyer.Rect.gameObject); Flyers.RemoveAt(i); continue; }
					flyer.Rect.anchoredPosition = new Vector2(flyer.X, flyer.Height + Mathf.Sin(flyer.Phase * 2.2f) * 18f);
					// Wings: a quick squash up and down.
					flyer.Rect.localScale = new Vector3(flyer.Right ? 1 : -1, 1f + Mathf.Sin(flyer.Phase * 14f) * 0.12f, 1);
					flyer.Rect.localRotation = Quaternion.Euler(0, 0, Mathf.Cos(flyer.Phase * 2.2f) * (flyer.Right ? 6f : -6f));
				}
			} catch (Exception e) {
				if (_loggedError) return;
				_loggedError = true;
				IdleLog.Error("Bird watching: the pets and birds on the page failed.", e);
			}
		}

		private static void AddWalker(float width) {
			var right = Random.Next(2) == 0; // walking towards the right, so coming in from the left
			// Never the same pet twice at once.
			// Every pet has its turn before any comes round again: they are drawn from a shuffled bag.
			Bag.RemoveAll(pet => !Pets.Contains(pet));
			if (Bag.Count == 0) {
				Bag.AddRange(Pets);
				for (var i = Bag.Count - 1; i > 0; i--) {
					var j = Random.Next(i + 1);
					var swap = Bag[i]; Bag[i] = Bag[j]; Bag[j] = swap;
				}
			}
			Sprite chosen = null;
			foreach (var pet in Bag) {
				var here = false;
				foreach (var other in Walkers) if (other.Pet == pet) here = true;
				if (!here) { chosen = pet; break; }
			}
			if (chosen == null) return;
			Bag.Remove(chosen);
			// Depth: the near ones are larger, lower and in front; the far ones smaller, higher and behind.
			var near = Between(0f, 1f);
			var image = Make("Pet", chosen, PetSize);
			var walker = new Walker {
				Pet = chosen,
				Near = near,
				Size = Mathf.Lerp(0.6f, 1.2f, near),
				Rect = image.rectTransform,
				Right = right,
				X = right ? -PetSize : width + PetSize,
				Stop = Between(width * 0.12f, width * 0.88f),
				Speed = Between(55f, 95f) * Mathf.Lerp(0.7f, 1.15f, near),
				Ground = Mathf.Lerp(78f, 4f, near),
				Phase = Between(0f, 3f),
			};
			walker.Rect.anchoredPosition = new Vector2(walker.X, walker.Ground);
			Walkers.Add(walker);
			// Drawn from the farthest to the nearest, with the birds over them all.
			var order = new List<Walker>(Walkers);
			order.Sort((a, b) => a.Near.CompareTo(b.Near));
			for (var i = 0; i < order.Count; i++) if (order[i].Rect != null) order[i].Rect.SetSiblingIndex(i);
			foreach (var flyer in Flyers) if (flyer.Rect != null) flyer.Rect.SetAsLastSibling();
		}

		private static void AddFlyer(float width, float height) {
			var right = Random.Next(2) == 0;
			var image = Make("Bird", BirdIcon.Sprite, BirdSize);
			image.raycastTarget = true;
			var flyer = new Flyer {
				Rect = image.rectTransform,
				Right = right,
				X = right ? -BirdSize : width + BirdSize,
				Height = Between(height * 0.45f, height * 0.82f),
				Speed = Between(110f, 210f),
			};
			flyer.Rect.anchoredPosition = new Vector2(flyer.X, flyer.Height);
			var button = image.gameObject.AddComponent<Button>();
			button.transition = Selectable.Transition.None;
			var caught = false;
			button.onClick.AddListener((UnityAction)(() => {
				if (caught) return;
				caught = true;
				try { BirdWatching.Clicked(); } catch (Exception e) { IdleLog.Error("Bird watching: the click on a bird failed.", e); }
				if (flyer.Rect != null) Object.Destroy(flyer.Rect.gameObject);
			}));
			Flyers.Add(flyer);
		}
	}
}
