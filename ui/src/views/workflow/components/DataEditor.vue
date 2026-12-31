<template>
  <div>
    <div v-for="(r, i) in rows" :key="i" class="row">
      <el-input v-model="r.key" placeholder="欄位名稱（例如 amount）" style="width: 180px" />
      <el-input v-model="r.value" placeholder="值" style="width: 220px" />
      <el-button link type="danger" icon="Delete" @click="rows.splice(i, 1)" />
    </div>
    <el-button link type="primary" icon="Plus" @click="rows.push({ key: '', value: '' })">新增欄位</el-button>
    <div class="hint">這些資料供流程的條件分支與「表單欄位指定簽核人」使用；數字會自動當成數字。</div>
  </div>
</template>

<script setup>
const rows = defineModel({ type: Array, default: () => [] })
</script>

<style scoped>
.row { display: flex; gap: 8px; margin-bottom: 8px }
.hint { color: #909399; font-size: 12px; margin-top: 6px }
</style>
