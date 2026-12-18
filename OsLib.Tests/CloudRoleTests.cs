using Newtonsoft.Json.Linq;

namespace OsLib.Tests;

public class CloudRoleTests
{
	[Fact]
	public void ConfiguredRolesResolveToTheirCloudRoots()
	{
		if (!Os.IsConfigLoaded)
			Assert.Skip("Cloud role tests require the real RAIkeep configuration.");
		var config = Assert.IsType<JObject>((object)Os.Config);

		CloudRoles.Validate(config);
		var cloud = config["Cloud"] as JObject;
		var test = (string?)config["TestDataCloud"];
		if (string.IsNullOrWhiteSpace(test) || cloud?[test]?.Type != JTokenType.String)
			Assert.Skip("Cloud role tests require a configured TestCloud.");

		Assert.Equal(test, Os.TestCloud);
		Assert.Equal((string?)cloud[test], CloudRoles.Root(config, test));
		Assert.Equal(CloudRoles.Root(config, test), CloudRoles.Root(config, test.ToLowerInvariant()));
		var live = (string?)config["LiveDataCloud"] ?? (string?)config["LiveCloud"] ?? (string?)(config["DefaultCloudOrder"] as JArray)?.FirstOrDefault();
		if (!string.IsNullOrWhiteSpace(live))
			Assert.Equal(live, Os.LiveCloud);
	}

	[Theory]
	[InlineData("{LiveDataCloud:'A',LiveMediaCloud:'B',TestDataCloud:'C',TestMediaCloud:'D',LiveCloud:'Unmapped',TestCloud:42}", "A","B","C","D")]
	[InlineData("{LiveCloud:'B',TestCloud:'D'}", "B",null,null,null)]
	[InlineData("{}", "A",null,null,null)]
	public void RolesResolveIndependently(string fields, string liveData, string? liveMedia, string? testData, string? testMedia)
	{
		using var input = new System.IO.StringReader(fields);
		using var reader = new Newtonsoft.Json.JsonTextReader(input) { DateParseHandling = Newtonsoft.Json.DateParseHandling.None };
		var document = JObject.Load(reader);
		document["Cloud"] = new JObject { ["A"] = "/a", ["B"] = "/b", ["C"] = "/c", ["D"] = "/d" };
		document["DefaultCloudOrder"] = new JArray("A");
		CloudRoles.Validate(document);
		Assert.Equal(liveData, CloudRoles.LiveData(document));
		if (document.ContainsKey("LiveCloud"))
			Assert.Equal(liveData, (string?)CloudRoles.WithLiveDataAlias(document)["LiveDataCloud"]);
		Assert.Equal(liveMedia, CloudRoles.LiveMedia(document));
		Assert.Equal(testData, CloudRoles.TestData(document));
		Assert.Equal(testMedia, CloudRoles.TestMedia(document));
	}

	[Theory]
	[InlineData("LiveDataCloud")]
	[InlineData("LiveMediaCloud")]
	[InlineData("TestDataCloud")]
	[InlineData("TestMediaCloud")]
	[InlineData("LiveCloud")]
	public void InvalidRoleIdentifiesTheKey(string key)
	{
		var document = new JObject { [key] = "Missing", ["Cloud"] = new JObject() };
		Assert.Contains(key, Assert.Throws<InvalidOperationException>(() => CloudRoles.Validate(document)).Message);
	}
}
