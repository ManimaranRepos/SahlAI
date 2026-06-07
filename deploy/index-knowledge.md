# Setting up the RAG knowledge base (Azure AI Search)

The bot answers from a client's real catalog/prices/policies when RAG is enabled. Steps:

## 1. Create an Azure AI Search service
```bash
az search service create -g sahlai-rg -n sahlai-search --sku basic -l uaenorth
az search admin-key show -g sahlai-rg --service-name sahlai-search   # copy a key
```

## 2. Create an index named "knowledge"
Use the Azure Portal (Search service → Indexes → Add index) or REST. Minimum fields:

| Field      | Type           | Notes                          |
|------------|----------------|--------------------------------|
| id         | Edm.String     | key                            |
| content    | Edm.String     | searchable — the text the bot uses |
| title      | Edm.String     | optional, searchable           |

## 3. Upload the client's knowledge as documents
Each document's `content` = one fact/snippet (a price, a policy, a service description). Example payload to `POST {endpoint}/indexes/knowledge/docs/index?api-version=2024-07-01`:

```json
{
  "value": [
    { "@search.action": "upload", "id": "1", "title": "Marina 2BR", "content": "2-bedroom apartments in Dubai Marina start at AED 1.9M, with sea-view units available and a 60/40 payment plan." },
    { "@search.action": "upload", "id": "2", "title": "Dental price", "content": "A dental check-up plus cleaning is AED 250, and free with Daman, AXA, Sukoon, or Thiqa insurance." },
    { "@search.action": "upload", "id": "3", "title": "Clinic hours", "content": "The clinic is open Monday to Saturday 9 AM to 9 PM, and Sunday 10 AM to 6 PM." }
  ]
}
```
Header: `api-key: <admin key>`.

## 4. Enable RAG in config
```json
"Rag": {
  "Enabled": true,
  "Endpoint": "https://sahlai-search.search.windows.net",
  "ApiKey": "<query or admin key>",
  "IndexName": "knowledge",
  "ContentField": "content",
  "TopK": 3
}
```

That's it — `ChatOrchestrator` now retrieves the top matches for each question and grounds the AI's answer in them.

## Upgrade path (optional)
For semantic/vector search, add an embedding field and use Azure OpenAI `text-embedding-3-small` to embed both documents and the query, then switch the search to vector mode. The current keyword search is enough for an MVP.
