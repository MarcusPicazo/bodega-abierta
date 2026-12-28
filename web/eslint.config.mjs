import next from "eslint-config-next";

const config = [...next, { ignores: [".next/**", "next-env.d.ts", "playwright-report/**", "test-results/**"] }];

export default config;
