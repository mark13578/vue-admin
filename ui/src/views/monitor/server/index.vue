<template>
  <div class="app-container">
    <el-row :gutter="10" v-if="server.cpu">
      <el-col :span="12" class="card-box">
        <el-card>
          <template #header><Cpu style="width: 1em; height: 1em; vertical-align: middle;" /> <span style="vertical-align: middle;">系統 CPU</span></template>
          <div class="el-table el-table--enable-row-hover el-table--medium">
            <table cellspacing="0" style="width: 100%;">
                <thead><tr><th class="el-table__cell is-leaf"><div class="cell">屬性</div></th><th class="el-table__cell is-leaf"><div class="cell">值</div></th></tr></thead>
                <tbody>
                <tr>
                  <td class="el-table__cell is-leaf"><div class="cell">核心數</div></td>
                  <td class="el-table__cell is-leaf"><div class="cell">{{ server.cpu.cpuNum }}</div></td>
                </tr>
                <tr>
                  <td class="el-table__cell is-leaf"><div class="cell">使用者使用率</div></td>
                  <td class="el-table__cell is-leaf"><div class="cell"><span v-if="server.cpu.used != null" :class="{'text-danger': server.cpu.used > 80}">{{ server.cpu.used }}%</span><span v-else class="text-muted">不支援</span></div></td>
                </tr>
                <tr>
                  <td class="el-table__cell is-leaf"><div class="cell">系統使用率</div></td>
                  <td class="el-table__cell is-leaf"><div class="cell"><span v-if="server.cpu.sys != null" :class="{'text-danger': server.cpu.sys > 80}">{{ server.cpu.sys }}%</span><span v-else class="text-muted">不支援</span></div></td>
                </tr>
                <tr>
                  <td class="el-table__cell is-leaf"><div class="cell">當前空閒率</div></td>
                  <td class="el-table__cell is-leaf"><div class="cell"><span v-if="server.cpu.free != null" :class="{'text-danger': server.cpu.free > 80}">{{ server.cpu.free }}%</span><span v-else class="text-muted">不支援</span></div></td>
                </tr>
                </tbody>
            </table>
          </div>
        </el-card>
      </el-col>

      <el-col :span="12" class="card-box">
        <el-card>
          <template #header><Tickets style="width: 1em; height: 1em; vertical-align: middle;" /> <span style="vertical-align: middle;">記憶體</span></template>
          <div class="el-table el-table--enable-row-hover el-table--medium">
            <table cellspacing="0" style="width: 100%;">
                <thead><tr><th class="el-table__cell is-leaf"><div class="cell">屬性</div></th><th class="el-table__cell is-leaf"><div class="cell">系統（實體記憶體）</div></th><th class="el-table__cell is-leaf"><div class="cell">本程序（.NET）</div></th></tr></thead>
                <tbody>
                <tr>
                  <td class="el-table__cell is-leaf"><div class="cell">總記憶體</div></td>
                  <td class="el-table__cell is-leaf"><div class="cell"><span v-if="server.mem.total != null">{{ server.mem.total }}G</span><span v-else class="text-muted">不支援</span></div></td>
                  <td class="el-table__cell is-leaf"><div class="cell">{{ server.runtime.mem.total }}M</div></td>
                </tr>
                <tr>
                  <td class="el-table__cell is-leaf"><div class="cell">已用記憶體</div></td>
                  <td class="el-table__cell is-leaf"><div class="cell"><span v-if="server.mem.used != null">{{ server.mem.used }}G</span><span v-else class="text-muted">不支援</span></div></td>
                  <td class="el-table__cell is-leaf"><div class="cell">{{ server.runtime.mem.used }}M</div></td>
                </tr>
                <tr>
                  <td class="el-table__cell is-leaf"><div class="cell">剩餘記憶體</div></td>
                  <td class="el-table__cell is-leaf"><div class="cell"><span v-if="server.mem.free != null">{{ server.mem.free }}G</span><span v-else class="text-muted">不支援</span></div></td>
                  <td class="el-table__cell is-leaf"><div class="cell">{{ server.runtime.mem.free }}M</div></td>
                </tr>
                <tr>
                  <td class="el-table__cell is-leaf"><div class="cell">使用率</div></td>
                  <td class="el-table__cell is-leaf"><div class="cell"><span v-if="server.mem.usage != null" :class="{'text-danger': server.mem.usage > 80}">{{ server.mem.usage }}%</span><span v-else class="text-muted">不支援</span></div></td>
                  <td class="el-table__cell is-leaf"><div class="cell"><span v-if="server.runtime.mem.usage != null" :class="{'text-danger': server.runtime.mem.usage > 80}">{{ server.runtime.mem.usage }}%</span><span v-else class="text-muted">不支援</span></div></td>
                </tr>
                </tbody>
            </table>
          </div>
        </el-card>
      </el-col>

      <el-col :span="24" class="card-box">
        <el-card>
          <template #header><Monitor style="width: 1em; height: 1em; vertical-align: middle;" /> <span style="vertical-align: middle;">伺服器資訊</span></template>
          <div class="el-table el-table--enable-row-hover el-table--medium">
            <table cellspacing="0" style="width: 100%; table-layout: fixed;">
                <colgroup><col style="width:14%"><col style="width:36%"><col style="width:14%"><col style="width:36%"></colgroup>
                <tbody>
                <tr>
                  <td class="el-table__cell is-leaf"><div class="cell">伺服器名稱</div></td>
                  <td class="el-table__cell is-leaf"><div class="cell">{{ server.sys.computerName }}</div></td>
                  <td class="el-table__cell is-leaf"><div class="cell">作業系統</div></td>
                  <td class="el-table__cell is-leaf"><div class="cell">{{ server.sys.osName }}</div></td>
                </tr>
                <tr>
                  <td class="el-table__cell is-leaf"><div class="cell">伺服器IP</div></td>
                  <td class="el-table__cell is-leaf"><div class="cell">{{ server.sys.computerIp }}</div></td>
                  <td class="el-table__cell is-leaf"><div class="cell">系統架構</div></td>
                  <td class="el-table__cell is-leaf"><div class="cell">{{ server.sys.osArch }}</div></td>
                </tr>
                </tbody>
            </table>
          </div>
        </el-card>
      </el-col>

      <el-col :span="24" class="card-box">
        <el-card>
          <template #header><Coin style="width: 1em; height: 1em; vertical-align: middle;" /> <span style="vertical-align: middle;">.NET 應用程式資訊</span></template>
          <div class="el-table el-table--enable-row-hover el-table--medium">
            <table cellspacing="0" style="width: 100%; table-layout: fixed;">
                <colgroup><col style="width:14%"><col style="width:36%"><col style="width:14%"><col style="width:36%"></colgroup>
                <tbody>
                <tr>
                  <td class="el-table__cell is-leaf"><div class="cell">執行階段</div></td>
                  <td class="el-table__cell is-leaf"><div class="cell">{{ server.runtime.name }} {{ server.runtime.version }}</div></td>
                  <td class="el-table__cell is-leaf"><div class="cell">環境</div></td>
                  <td class="el-table__cell is-leaf"><div class="cell">{{ server.runtime.environment }}</div></td>
                </tr>
                <tr>
                  <td class="el-table__cell is-leaf"><div class="cell">啟動時間</div></td>
                  <td class="el-table__cell is-leaf"><div class="cell">{{ server.runtime.startTime }}</div></td>
                  <td class="el-table__cell is-leaf"><div class="cell">執行時長</div></td>
                  <td class="el-table__cell is-leaf"><div class="cell">{{ server.runtime.runTime }}</div></td>
                </tr>
                <tr>
                  <td class="el-table__cell is-leaf"><div class="cell">程序 ID</div></td>
                  <td class="el-table__cell is-leaf"><div class="cell">{{ server.runtime.processId }}</div></td>
                  <td class="el-table__cell is-leaf"><div class="cell">程序 CPU 使用率</div></td>
                  <td class="el-table__cell is-leaf"><div class="cell"><span v-if="server.runtime.cpuUsage != null" :class="{'text-danger': server.runtime.cpuUsage > 80}">{{ server.runtime.cpuUsage }}%</span><span v-else class="text-muted">不支援</span></div></td>
                </tr>
                <tr>
                  <td class="el-table__cell is-leaf"><div class="cell">執行緒數</div></td>
                  <td class="el-table__cell is-leaf"><div class="cell">{{ server.runtime.threadCount }}（執行緒集區 {{ server.runtime.threadPoolThreads }}）</div></td>
                  <td class="el-table__cell is-leaf"><div class="cell">控制代碼數</div></td>
                  <td class="el-table__cell is-leaf"><div class="cell">{{ server.runtime.handleCount }}</div></td>
                </tr>
                <tr>
                  <td class="el-table__cell is-leaf"><div class="cell">GC 模式</div></td>
                  <td class="el-table__cell is-leaf"><div class="cell">{{ server.runtime.gcMode }}</div></td>
                  <td class="el-table__cell is-leaf"><div class="cell">GC 堆積大小</div></td>
                  <td class="el-table__cell is-leaf"><div class="cell">{{ server.runtime.gcHeapMb }}M</div></td>
                </tr>
                <tr>
                  <td class="el-table__cell is-leaf"><div class="cell">GC 次數</div></td>
                  <td class="el-table__cell is-leaf"><div class="cell">Gen0：{{ server.runtime.gcGen0 }}　Gen1：{{ server.runtime.gcGen1 }}　Gen2：{{ server.runtime.gcGen2 }}</div></td>
                  <td class="el-table__cell is-leaf"><div class="cell">框架</div></td>
                  <td class="el-table__cell is-leaf"><div class="cell">{{ server.runtime.framework }}</div></td>
                </tr>
                <tr>
                  <td class="el-table__cell is-leaf"><div class="cell">執行階段路徑</div></td>
                  <td colspan="3" class="el-table__cell is-leaf"><div class="cell">{{ server.runtime.home }}</div></td>
                </tr>
                <tr>
                  <td class="el-table__cell is-leaf"><div class="cell">專案路徑</div></td>
                  <td colspan="3" class="el-table__cell is-leaf"><div class="cell">{{ server.sys.userDir }}</div></td>
                </tr>
                <tr>
                  <td class="el-table__cell is-leaf"><div class="cell">執行引數</div></td>
                  <td colspan="3" class="el-table__cell is-leaf"><div class="cell">{{ server.runtime.inputArgs }}</div></td>
                </tr>
                </tbody>
            </table>
          </div>
        </el-card>
      </el-col>

      <el-col :span="24" class="card-box">
        <el-card>
          <template #header><MessageBox style="width: 1em; height: 1em; vertical-align: middle;" /> <span style="vertical-align: middle;">磁碟狀態</span></template>
          <div class="el-table el-table--enable-row-hover el-table--medium">
            <table cellspacing="0" style="width: 100%;">
                <thead>
                <tr>
                  <th class="el-table__cell is-leaf"><div class="cell">磁碟機代號路徑</div></th>
                  <th class="el-table__cell is-leaf"><div class="cell">檔案系統</div></th>
                  <th class="el-table__cell is-leaf"><div class="cell">磁碟機代號型別</div></th>
                  <th class="el-table__cell is-leaf"><div class="cell">總大小</div></th>
                  <th class="el-table__cell is-leaf"><div class="cell">可用大小</div></th>
                  <th class="el-table__cell is-leaf"><div class="cell">已用大小</div></th>
                  <th class="el-table__cell is-leaf"><div class="cell">已用百分比</div></th>
                </tr>
                </thead>
                <tbody>
                <tr v-for="(sysFile, index) in server.sysFiles" :key="index">
                  <td class="el-table__cell is-leaf"><div class="cell">{{ sysFile.dirName }}</div></td>
                  <td class="el-table__cell is-leaf"><div class="cell">{{ sysFile.sysTypeName }}</div></td>
                  <td class="el-table__cell is-leaf"><div class="cell">{{ sysFile.typeName }}</div></td>
                  <td class="el-table__cell is-leaf"><div class="cell">{{ sysFile.total }}</div></td>
                  <td class="el-table__cell is-leaf"><div class="cell">{{ sysFile.free }}</div></td>
                  <td class="el-table__cell is-leaf"><div class="cell">{{ sysFile.used }}</div></td>
                  <td class="el-table__cell is-leaf"><div class="cell" :class="{'text-danger': sysFile.usage > 80}">{{ sysFile.usage }}%</div></td>
                </tr>
                </tbody>
            </table>
          </div>
        </el-card>
      </el-col>
    </el-row>
  </div>
</template>

<script setup>
import { getServer } from '@/api/monitor/server'

const server = ref({})
const { proxy } = getCurrentInstance()

function getList() {
  proxy.$modal.loading("正在載入服務監控資料，請稍候！")
  getServer().then(response => {
    server.value = response.data
    proxy.$modal.closeLoading()
  })
}

getList()
</script>
